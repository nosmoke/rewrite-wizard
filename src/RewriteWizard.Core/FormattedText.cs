using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RewriteWizard.Core;

/// <summary>A result to show and paste. Html is clipboard data, and null when there is no formatting to keep.</summary>
/// <param name="Reply">The answer as it arrived, with its stand-ins, for a follow-up request. Only set together with Html.</param>
public sealed record Answer(string Text, byte[]? Html = null, string Reply = "");

/// <summary>
/// Text copied with its formatting. Claude gets short stand-ins such as &lt;b_1&gt; in place of the real HTML tags.
/// They are swapped back afterwards, so that fonts, links and lists return exactly as the other app wrote them.
/// </summary>
public sealed partial class FormattedText
{
    private sealed record Tag(string Name, string Html, bool Single, string Shown = "");

    private static readonly HashSet<string> Ignored = ["html", "head", "body", "meta", "link", "base", "o:p"];
    private static readonly HashSet<string> Singles = ["br", "img", "hr", "wbr", "col", "input"];
    private static readonly HashSet<string> Blocks =
    [
        "p", "div", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6", "table", "thead", "tbody", "tfoot", "tr", "td", "th",
        "blockquote", "pre", "section", "article", "hr", "dl", "dt", "dd", "br",
    ];
    private static readonly HashSet<string> Visible =
    [
        "strong", "b", "em", "i", "u", "s", "strike", "del", "a", "li", "h1", "h2", "h3", "h4", "h5", "h6", "table", "code", "pre",
        "mark", "sub", "sup", "img",
    ];

    private readonly byte[] _before;
    private readonly byte[] _after;
    private readonly string _source;
    private readonly string _original;
    private readonly Dictionary<string, Tag> _tags = [];

    /// <summary>The text with stand-ins, for Claude.</summary>
    public string Markup { get; private set; } = "";

    private FormattedText(byte[] before, byte[] after, string source, string original) =>
        (_before, _after, _source, _original) = (before, after, source, original);

    /// <summary>
    /// Reads the "HTML Format" clipboard data. Returns null when it has no visible formatting or can't be followed.
    /// The app then works with plain text.
    /// </summary>
    public static FormattedText? Read(byte[]? data, string plainText)
    {
        if (data is null || data.Length > 4_000_000 || string.IsNullOrWhiteSpace(plainText)) return null;
        var header = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 2000));
        int? Offset(string name) => Regex.Match(header, name + @":\s*(-?\d+)") is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) ? n : null;
        if (Offset("StartFragment") is not { } start || Offset("EndFragment") is not { } end || start < 0 || end <= start || end > data.Length) return null;
        var from = Offset("StartHTML") is { } h && h > 0 && h <= start ? h : start;
        var to = Offset("EndHTML") is { } e && e >= end && e <= data.Length ? e : end;
        var source = Regex.Match(header, @"SourceURL:[^\r\n]+").Value;
        var result = new FormattedText(data[from..start], data[end..to], source, plainText);
        return result.Encode(Encoding.UTF8.GetString(data, start, end - start)) ? result : null;
    }

    private bool Encode(string html)
    {
        var markup = new StringBuilder();
        var names = new Dictionary<string, string>();
        var open = new Stack<(string Html, string Name)>();
        var visible = false;
        var exact = 0; // Inside <pre>, where line breaks count.
        var last = 0;
        var afterBlock = true;

        foreach (Match m in HtmlParts().Matches(html))
        {
            AddText(html[last..m.Index]);
            last = m.Index + m.Length;
            if (m.Groups["bullet"].Success)
            {
                // Word writes the bullet or number of a list item as text between these marks.
                visible = true;
                afterBlock = false;
                var shown = Spaces().Replace(WebUtility.HtmlDecode(Regex.Replace(m.Value, "<[^>]*>", "")), " ").Trim();
                markup.Append($"<{Name(m.Value, "bullet", single: true, shown is "·" or "o" or "§" ? "•" : shown)}/>");
                continue;
            }
            if (!m.Groups["tag"].Success) continue;
            var tag = m.Groups["tag"].Value.ToLowerInvariant();
            if (Ignored.Contains(tag)) continue;
            afterBlock = Blocks.Contains(tag);
            if (m.Value.StartsWith("</"))
            {
                if (Singles.Contains(tag)) continue;
                if (open.Count == 0 || open.Peek().Html != tag) return false;
                markup.Append($"</{open.Pop().Name}>");
                if (tag == "pre") exact--;
                if (Blocks.Contains(tag)) markup.Append('\n');
                continue;
            }
            visible |= IsVisible(tag, m.Value);
            var single = Singles.Contains(tag) || m.Value.EndsWith("/>");
            var name = Name(m.Value, tag, single);
            markup.Append(single ? $"<{name}/>" : $"<{name}>");
            if (single) continue;
            open.Push((tag, name));
            if (tag == "pre") exact++;
        }
        AddText(html[last..]);
        Markup = Regex.Replace(markup.ToString(), "\n{2,}", "\n").Trim('\n');
        return visible && open.Count == 0 && Markup.Length <= PromptBuilder.MaxCharacters;

        void AddText(string text)
        {
            if (text.Length == 0) return;
            // Line breaks in the HTML source are only spaces.
            if (exact == 0)
            {
                text = LineBreaks().Replace(text, " ");
                if (text == " " && afterBlock) return;
            }
            afterBlock = false;
            markup.Append(WebUtility.HtmlDecode(text));
        }

        string Name(string tagHtml, string tag, bool single, string shown = "")
        {
            if (names.TryGetValue(tagHtml, out var known)) return known;
            var name = $"{Regex.Replace(tag, "[^a-z0-9]", "")}_{names.Count + 1}";
            names[tagHtml] = name;
            _tags[name] = new(tag, tagHtml, single, shown);
            return name;
        }
    }

    /// <summary>The original, written out the way <see cref="Apply"/> does, so that the two can be compared.</summary>
    public string Original => Apply(Markup).Text;

    private static bool IsVisible(string tag, string html)
    {
        // Google Docs wraps everything in a <b> that is not bold.
        if (tag == "b" && Regex.IsMatch(html, @"font-weight:\s*(normal|[1-5]00)", RegexOptions.IgnoreCase)) return false;
        return Visible.Contains(tag) || VisibleStyle().IsMatch(html);
    }

    /// <summary>Removes the stand-ins, also half of one at the end, to show an answer that is still arriving.</summary>
    public static string Strip(string markup) => Regex.Replace(StandIns().Replace(markup, ""), @"</?[a-z0-9]*(_\d*)?/?$", "");

    /// <summary>Turns Claude's answer into text and clipboard HTML. The HTML is null when the stand-ins came back damaged.</summary>
    public Answer Apply(string reply)
    {
        reply = reply.Trim().ReplaceLineEndings("\n");
        var plain = new PlainWriter(blankLines: Regex.IsMatch(_original, @"\n[ \t]*\r?\n"));
        var html = new StringBuilder();
        var open = new Stack<string>();
        var ok = false;
        var anyBlock = false;
        var last = 0;
        var flip = TextTools.IsRightToLeft(Strip(reply)) != TextTools.IsRightToLeft(_original);
        var direction = TextTools.IsRightToLeft(Strip(reply)) ? "rtl" : "ltr";
        var parts = StandIns().Matches(reply);
        var afterBlock = true;

        for (var i = 0; i <= parts.Count; i++)
        {
            var m = i < parts.Count ? parts[i] : null;
            var tag = m is null ? null : _tags.GetValueOrDefault(m.Groups["name"].Value);
            if (m is not null && tag is null) return Damaged();
            var block = tag is null || Blocks.Contains(tag.Name);
            AddText(reply[last..(m?.Index ?? reply.Length)], afterBlock, block);
            if (m is null) break;
            last = m.Index + m.Length;
            afterBlock = block;
            anyBlock |= block && tag!.Name != "br";
            var name = m.Groups["name"].Value;
            ok = true;
            if (m.Value.StartsWith("</"))
            {
                if (tag!.Single) continue;
                if (open.Count == 0 || open.Pop() != name) return Damaged();
                html.Append($"</{tag.Name}>");
                plain.Close(tag.Name);
                continue;
            }
            html.Append(flip && block && tag!.Name is not ("br" or "hr") ? WithDirection(tag.Html, direction) : tag!.Html);
            plain.Open(tag.Name, tag.Shown);
            if (!tag.Single) open.Push(name);
        }
        if (!ok || open.Count > 0) return Damaged();

        var body = html.ToString();
        if (!anyBlock)
        {
            // Spaces at the edges of the selection matter only inside a line.
            var trimmed = _original.Trim();
            body = _original[.._original.IndexOf(trimmed, StringComparison.Ordinal)].Trim('\r', '\n') + body
                + _original[_original.TrimEnd().Length..].Trim('\r', '\n');
        }
        return new(TextTools.FitToOriginal(_original, plain.ToString()), Pack(body), reply);

        Answer Damaged() => new(TextTools.FitToOriginal(_original, Strip(reply)));

        void AddText(string text, bool afterBlock, bool beforeBlock)
        {
            if (text.Length == 0) return;
            var exact = open.Any(n => _tags[n].Name == "pre");
            if (!exact)
            {
                if (afterBlock && text.TrimStart(' ').StartsWith('\n')) text = text.TrimStart(' ', '\n');
                if (beforeBlock && text.TrimEnd(' ').EndsWith('\n')) text = text.TrimEnd(' ', '\n');
            }
            plain.Text(text);
            var encoded = WebUtility.HtmlEncode(text);
            html.Append(exact ? encoded : encoded.Replace("\n", "<br>"));
        }
    }

    private static string WithDirection(string tag, string direction)
    {
        tag = Regex.Replace(tag, @"\s+dir\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)", "", RegexOptions.IgnoreCase);
        tag = Regex.Replace(tag, @"(?<=[;""'\s])(direction|text-align)\s*:\s*(ltr|rtl|left|right|start)\s*;?", "", RegexOptions.IgnoreCase);
        return Regex.Replace(tag, @"^<[^\s>/]+", m => $"{m.Value} dir=\"{direction}\"");
    }

    /// <summary>Puts the fragment back into the page it came from, whose styles it can depend on.</summary>
    private byte[] Pack(string fragment)
    {
        var body = Encoding.UTF8.GetBytes(fragment);
        var before = _before.Length > 0 ? _before : "<html><body><!--StartFragment-->"u8.ToArray();
        var after = _before.Length > 0 ? _after : "<!--EndFragment--></body></html>"u8.ToArray();
        string Header(int html, int start, int end, int all) =>
            $"Version:1.0\r\nStartHTML:{html:D10}\r\nEndHTML:{all:D10}\r\nStartFragment:{start:D10}\r\nEndFragment:{end:D10}\r\n"
            + (_source.Length > 0 ? _source + "\r\n" : "");
        var size = Encoding.UTF8.GetByteCount(Header(0, 0, 0, 0));
        var start = size + before.Length;
        var end = start + body.Length;
        return [.. Encoding.UTF8.GetBytes(Header(size, start, end, end + after.Length)), .. before, .. body, .. after, 0];
    }

    /// <summary>Writes the text the way it reads without formatting.</summary>
    private sealed class PlainWriter(bool blankLines)
    {
        private readonly StringBuilder _text = new();
        private readonly Stack<int> _numbers = new(); // -1 for a list with bullets
        private int _breaks;

        public void Open(string tag, string shown)
        {
            if (tag == "br") _text.Append('\n');
            else if (tag == "bullet") Text(shown + " ");
            else if (tag is "td" or "th")
            {
                if (_breaks == 0 && _text.Length > 0 && _text[^1] is not ('\n' or '\t')) _text.Append('\t');
            }
            else if (Blocks.Contains(tag)) Break(tag);
            if (tag is "ul" or "ol") _numbers.Push(tag == "ul" ? -1 : 0);
            if (tag != "li") return;
            var number = _numbers.Count > 0 ? _numbers.Pop() : -1;
            if (number >= 0) number++;
            _numbers.Push(number);
            Text(number < 0 ? "• " : $"{number}. ");
        }

        public void Close(string tag)
        {
            if (tag is "ul" or "ol" && _numbers.Count > 0) _numbers.Pop();
            if (Blocks.Contains(tag) && tag is not ("td" or "th")) Break(tag);
        }

        public void Text(string text)
        {
            if (text.Length == 0) return;
            if (_text.Length > 0)
            {
                var have = 0;
                while (have < _text.Length && _text[^(have + 1)] == '\n') have++;
                if (_breaks > have) _text.Append('\n', _breaks - have);
            }
            _breaks = 0;
            _text.Append(text);
        }

        private void Break(string tag)
        {
            var wide = blankLines && _numbers.Count == 0
                && tag is ("p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "blockquote" or "pre" or "ul" or "ol");
            _breaks = Math.Max(_breaks, wide ? 2 : 1);
            // A paragraph inside a list item starts right after its bullet.
            if (_text.Length > 1 && _text[^1] == ' ' && _text[^2] is '•' or '.' && _numbers.Count > 0 && _breaks < 2) _breaks = 0;
        }

        public override string ToString() => _text.ToString();
    }

    [GeneratedRegex(@"(?<bullet><!(?:--)?\[if !supportLists\](?:--)?>.*?<!(?:--)?\[endif\](?:--)?>)|<!--.*?-->|<!\[.*?\]>|<(?<skip>style|script|title|xml)\b.*?</\k<skip>\s*>|</?(?<tag>[a-z][\w:-]*)(?:""[^""]*""|'[^']*'|[^'"">])*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlParts();

    [GeneratedRegex(@"</?(?<name>[a-z][a-z0-9]*_\d+)\s*/?>")]
    private static partial Regex StandIns();

    [GeneratedRegex(@"font-weight:\s*(bold|[6-9]00)|font-style:\s*italic|text-decoration[a-z-]*:[^;""']*(underline|line-through)|mso-list:\s*l\d", RegexOptions.IgnoreCase)]
    private static partial Regex VisibleStyle();

    [GeneratedRegex(@"[ \t]*[\r\n]+[ \t\r\n]*")]
    private static partial Regex LineBreaks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
