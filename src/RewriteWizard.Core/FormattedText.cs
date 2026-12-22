using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RewriteWizard.Core;

/// <summary>A result to show and paste. Html is clipboard data, and null when there is no formatting to keep.</summary>
/// <param name="Reply">The answer as it arrived, with its stand-ins, for a follow-up request. Only set together with Html.</param>
public sealed record Answer(string Text, byte[]? Html = null, string Reply = "")
{
    /// <summary>What the answer belongs to, for editing it. Only set together with Html.</summary>
    public FormattedText? Source { get; init; }

    /// <summary>The text in pieces that look the same, without its outer spaces and with "\n" as the line break. Only set together with Html.</summary>
    public IReadOnlyList<LookPart>? Looks { get; init; }

    /// <summary>The same answer after the user changed its text. The formatting stays where the change leaves room for it.</summary>
    public Answer Edit(string text) => Source?.Edit(Reply, text) ?? new(text.ReplaceLineEndings("\r\n"));
}

/// <summary>How a piece of text looks in the preview.</summary>
[Flags]
public enum TextLook { None = 0, Bold = 1, Italic = 2, Underline = 4, Strike = 8, Link = 16 }

public sealed record LookPart(string Text, TextLook Look);

/// <summary>
/// Text copied with its formatting. Claude gets short stand-ins such as &lt;b_1&gt; in place of the real HTML tags.
/// They are swapped back afterwards, so that fonts, links and lists return exactly as the other app wrote them.
/// </summary>
public sealed partial class FormattedText
{
    private sealed record Tag(string Name, string Html, bool Single, string Shown = "");

    /// <summary>Where a character of the plain text comes from: a place in the reply, a stand-in that is written as text, or neither (At is -1).</summary>
    private readonly record struct Origin(int At, int TagLength, TextLook Look);

    // Marks a deleted character while an edit is worked in. No text uses it.
    private const char Gone = '\uE000';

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

    // HTML may leave out the end of these.
    private static readonly HashSet<string> MayStayOpen = ["p", "li", "dt", "dd", "td", "th", "tr", "thead", "tbody", "tfoot"];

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
            if (m.Value.StartsWith("</"))
            {
                // A <p> that ended where a list or table started can still be closed afterwards.
                if (Singles.Contains(tag) || (tag == "p" && open.All(o => o.Html != "p"))) continue;
                while (open.Count > 0 && open.Peek().Html != tag && MayStayOpen.Contains(open.Peek().Html)) CloseImplied();
                if (open.Count == 0 || open.Peek().Html != tag) return false;
                afterBlock = Blocks.Contains(tag);
                markup.Append($"</{open.Pop().Name}>");
                if (tag == "pre") exact--;
                if (Blocks.Contains(tag)) markup.Append('\n');
                continue;
            }
            while (open.Count > 0 && Ends(open.Peek().Html, tag)) CloseImplied();
            afterBlock = Blocks.Contains(tag);
            visible |= IsVisible(tag, m.Value);
            var single = Singles.Contains(tag) || m.Value.EndsWith("/>");
            var name = Name(m.Value, tag, single);
            markup.Append(single ? $"<{name}/>" : $"<{name}>");
            if (single) continue;
            open.Push((tag, name));
            if (tag == "pre") exact++;
        }
        AddText(html[last..]);
        while (open.Count > 0 && MayStayOpen.Contains(open.Peek().Html)) CloseImplied();
        Markup = Regex.Replace(markup.ToString(), "\n{2,}", "\n").Trim('\n');
        return visible && open.Count == 0 && Markup.Length <= PromptBuilder.MaxCharacters;

        // Writes the end that the HTML left out, so that Claude always sees pairs.
        void CloseImplied()
        {
            while (exact == 0 && markup.Length > 0 && markup[^1] == ' ') markup.Length--;
            markup.Append($"</{open.Pop().Name}>\n");
        }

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

    /// <summary>Whether an element whose end was left out ends where the next one starts.</summary>
    private static bool Ends(string open, string next) => open switch
    {
        "p" => Blocks.Contains(next) && next != "br",
        "li" => next == "li",
        "dt" or "dd" => next is "dt" or "dd",
        "td" or "th" => next is "td" or "th" or "tr" or "thead" or "tbody" or "tfoot",
        "tr" => next is "tr" or "thead" or "tbody" or "tfoot",
        "thead" or "tbody" or "tfoot" => next is "tbody" or "tfoot",
        _ => false,
    };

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
        var (answer, origins) = Write(reply);
        if (origins is null) return answer;
        var text = answer.Text.Trim().ReplaceLineEndings("\n");
        var looks = new List<LookPart>();
        for (int from = 0, to = 1; to <= text.Length; to++)
        {
            if (to < text.Length && origins[to].Look == origins[from].Look) continue;
            looks.Add(new(text[from..to], origins[from].Look));
            from = to;
        }
        return answer with { Source = this, Looks = looks };
    }

    /// <summary>Works a change of the plain text into the reply. Without room for it, as when two paragraphs become one, the formatting goes.</summary>
    public Answer Edit(string reply, string edited)
    {
        edited = edited.Trim().ReplaceLineEndings("\n");
        var asPlain = new Answer(TextTools.FitToOriginal(_original, edited));
        reply = reply.Trim().ReplaceLineEndings("\n");
        var (before, origins) = Write(reply);
        if (origins is null || edited.Length == 0 || reply.Contains(Gone)) return asPlain;
        var text = before.Text.Trim().ReplaceLineEndings("\n");
        if (TextDiff.Steps(text, edited) is not { } steps) return asPlain;

        var markup = reply.ToCharArray();
        var inserts = new SortedDictionary<int, string>();
        var at = 0;
        for (var i = 0; i < steps.Count;)
        {
            if (steps[i].Kind == DiffKind.Same)
            {
                at += steps[i++].Word.Length;
                continue;
            }
            // One change: everything removed and added up to the next word that stayed.
            var start = at;
            var added = "";
            for (; i < steps.Count && steps[i].Kind != DiffKind.Same; i++)
            {
                if (steps[i].Kind == DiffKind.Added) added += steps[i].Word;
                else at += steps[i].Word.Length;
            }
            // A new line belongs to the line above it, and not to the bullet or paragraph below.
            var into = at;
            for (; at == start && into > 0 && text[into - 1] == '\n' && added.EndsWith('\n'); into--) added = "\n" + added[..^1];
            // A word added after a bold one starts behind the space, where it is not bold.
            if (at == start && into == at && into < text.Length && text[into] == ' ' && added.StartsWith(' ')) (added, into) = (added[1..] + " ", into + 1);
            var place = -1;
            for (var c = start; c < at; c++)
            {
                var from = origins[c];
                if (from.At < 0) continue;
                if (from.TagLength == 0 && place < 0) place = from.At;
                Array.Fill(markup, Gone, from.At, Math.Max(1, from.TagLength));
            }
            if (added.Length == 0) continue;
            if (place < 0 && start == at && into > 0 && origins[into - 1] is { At: >= 0, TagLength: 0 } left) place = left.At + 1;
            if (place < 0 && into < text.Length && origins[into] is { At: >= 0, TagLength: 0 } right) place = right.At;
            // Between two line breaks, or after the last one.
            if (place < 0 && into > 0 && origins[into - 1] is { At: >= 0 } tag) place = tag.At + tag.TagLength;
            if (place < 0) return asPlain;
            inserts[place] = inserts.GetValueOrDefault(place) + added;
        }

        var result = new StringBuilder();
        for (var i = 0; i <= markup.Length; i++)
        {
            if (inserts.TryGetValue(i, out var added)) result.Append(added);
            if (i < markup.Length) result.Append(markup[i]);
        }
        // A paragraph, list item or bold word that lost all its text goes too. Table cells stay.
        var changed = result.ToString();
        for (var last = ""; last != changed;) changed = Emptied().Replace(last = changed, Gone.ToString());
        var answer = Apply(changed.Replace(Gone.ToString(), ""));
        // The numbers of a list are written by the app that shows it, so they can differ.
        return answer.Html is not null && Comparable(answer.Text) == Comparable(edited) ? answer : asPlain;

        static string Comparable(string text) =>
            string.Join("\n", text.Trim().ReplaceLineEndings("\n").Split('\n').Select(l => ListNumber().Replace(l, "").Trim(' ')));
    }

    private (Answer Answer, IReadOnlyList<Origin>? Origins) Write(string reply)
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
            AddText(last, m?.Index ?? reply.Length, afterBlock, block);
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
            plain.Open(tag.Name, tag.Shown, new(m.Index, m.Length, Look()));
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
        var written = plain.ToString();
        var trimmedText = written.Trim();
        if (trimmedText.Length == 0) return (new(TextTools.FitToOriginal(_original, written), Pack(body), reply), null);
        var skipped = written.Length - written.TrimStart().Length;
        return (new(TextTools.FitToOriginal(_original, written), Pack(body), reply), plain.Origins.GetRange(skipped, trimmedText.Length));

        (Answer, IReadOnlyList<Origin>?) Damaged() => (new(TextTools.FitToOriginal(_original, Strip(reply))), null);

        TextLook Look() => open.Reverse().Aggregate(TextLook.None, (look, name) => LookInside(look, _tags[name]));

        void AddText(int from, int to, bool afterBlock, bool beforeBlock)
        {
            var text = reply[from..to];
            if (text.Length == 0) return;
            var exact = open.Any(n => _tags[n].Name == "pre");
            if (!exact)
            {
                if (afterBlock && text.TrimStart(' ').StartsWith('\n')) text = text.TrimStart(' ', '\n');
                from = to - text.Length;
                if (beforeBlock && text.TrimEnd(' ').EndsWith('\n')) text = text.TrimEnd(' ', '\n');
            }
            plain.Text(text, new(from, 0, Look()));
            var encoded = WebUtility.HtmlEncode(text);
            html.Append(exact ? encoded : encoded.Replace("\n", "<br>"));
        }
    }

    private static TextLook LookInside(TextLook look, Tag tag)
    {
        look |= tag.Name switch
        {
            "b" or "strong" or "th" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => TextLook.Bold,
            "i" or "em" => TextLook.Italic,
            "u" => TextLook.Underline,
            "s" or "strike" or "del" => TextLook.Strike,
            "a" when tag.Html.Contains("href", StringComparison.OrdinalIgnoreCase) => TextLook.Link,
            _ => TextLook.None,
        };
        foreach (Match m in LookStyle().Matches(tag.Html))
        {
            var value = m.Groups["value"].Value.ToLowerInvariant();
            void Set(TextLook part, bool on) => look = on ? look | part : look & ~part;
            switch (m.Groups["name"].Value.ToLowerInvariant())
            {
                case "font-weight": Set(TextLook.Bold, value.Contains("bold") || (int.TryParse(value.Trim(), out var weight) && weight >= 600)); break;
                case "font-style": Set(TextLook.Italic, value.Contains("italic")); break;
                case "text-decoration" or "text-decoration-line":
                    if (value.Contains("underline")) look |= TextLook.Underline;
                    if (value.Contains("line-through")) look |= TextLook.Strike;
                    break;
            }
        }
        return look;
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

        /// <summary>One for each character.</summary>
        public List<Origin> Origins { get; } = [];

        public void Open(string tag, string shown, Origin origin)
        {
            if (tag == "br") Put("\n", origin);
            else if (tag == "bullet") Text(shown + " ", origin);
            else if (tag is "td" or "th")
            {
                if (_breaks == 0 && _text.Length > 0 && _text[^1] is not ('\n' or '\t')) Put("\t", Nowhere);
            }
            else if (Blocks.Contains(tag)) Break(tag);
            if (tag is "ul" or "ol") _numbers.Push(tag == "ul" ? -1 : 0);
            if (tag != "li") return;
            var number = _numbers.Count > 0 ? _numbers.Pop() : -1;
            if (number >= 0) number++;
            _numbers.Push(number);
            Text(number < 0 ? "• " : $"{number}. ", Nowhere);
        }

        public void Close(string tag)
        {
            if (tag is "ul" or "ol" && _numbers.Count > 0) _numbers.Pop();
            if (Blocks.Contains(tag) && tag is not ("td" or "th")) Break(tag);
        }

        private static Origin Nowhere => new(-1, 0, TextLook.None);

        private void Put(string text, Origin origin)
        {
            _text.Append(text);
            for (var i = 0; i < text.Length; i++) Origins.Add(origin is { At: >= 0, TagLength: 0 } ? origin with { At = origin.At + i } : origin);
        }

        public void Text(string text, Origin origin)
        {
            if (text.Length == 0) return;
            if (_text.Length > 0)
            {
                var have = 0;
                while (have < _text.Length && _text[^(have + 1)] == '\n') have++;
                if (_breaks > have) Put(new string('\n', _breaks - have), Nowhere);
            }
            _breaks = 0;
            Put(text, origin);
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

    [GeneratedRegex(@"(?<![\w-])(?<name>font-weight|font-style|text-decoration(?:-line)?)\s*:\s*(?<value>[^;""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex LookStyle();

    [GeneratedRegex(@"<(?<name>(?!(?:td|th|tr|thead|tbody|tfoot|table)_)[a-z][a-z0-9]*_\d+)>\s*\uE000[\s\uE000]*</\k<name>>")]
    private static partial Regex Emptied();

    [GeneratedRegex(@"^\d+\. ")]
    private static partial Regex ListNumber();

    [GeneratedRegex(@"[ \t]*[\r\n]+[ \t\r\n]*")]
    private static partial Regex LineBreaks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
