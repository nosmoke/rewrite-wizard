using System.Text.RegularExpressions;

namespace RewriteWizard.Core;

/// <summary>A mistake in a text, and what to put there. Old and New are never empty.</summary>
public sealed record Suggestion(int Start, string Old, string New);

/// <summary>
/// Keeps track of what to check in the text box that the user writes in, and of the suggestions for it. Only paragraphs that the user
/// changed are sent, and each of them once. Everything stays in memory.
/// </summary>
public sealed partial class LiveCheck
{
    /// <summary>One request holds no more than this. A longer paragraph is left alone.</summary>
    public const int MaxCharacters = 4000;
    private const int Remembered = 500;

    private const string Instruction =
        "Proofread the text like a careful editor, and correct every mistake, also the small ones: spelling, grammar, word order, missing or "
        + "wrong punctuation, capital letters, and doubled or missing spaces. Each line is a paragraph of its own. A sentence starts with a "
        + "capital letter, in languages that have them, and ends with a period, a question mark or an exclamation mark, in casual "
        + "messages and in lines of one or two words too. Only titles, greetings, names, sign-offs and list items need no end mark. Where a sentence is broken, repair it "
        + "with as few changes as possible, also when that means moving, adding or replacing words. Every line has to be correct on its "
        + "own, however short it is, so look at each one again before you answer. Leave what is already correct exactly as it is, and "
        + "keep the meaning, the tone, names, links and code. Keep every line break, so that the result has exactly as many lines as "
        + "the text. Write in the same language as the original text. If there are no mistakes, return the text unchanged.\n\n"
        + "Examples:\n\"i dont knwo where is it\" becomes \"I don't know where it is.\"\n\"me want go home\" becomes \"I want to go "
        + "home.\"\n\"she dont likes it\" becomes \"She doesn't like it.\"\n\"what now\" becomes \"What now?\"\n\"yes that are fine\" becomes "
        + "\"Yes, that is fine.\"";

    private const string StillWriting =
        "\n\nThe user may still be typing the last line. If it breaks off where more words have to follow, as in \"I wanted to\", correct "
        + "the words that are there, and add no words and no period. Otherwise treat it like every other line.";

    // For each paragraph, what was found in it. An empty list means that it is fine, or was there before the user began.
    private readonly Dictionary<string, List<Suggestion>> _known = [];
    private readonly Queue<string> _order = [];
    private readonly HashSet<string> _old = [];
    private readonly HashSet<string> _alone = [];
    // Checked while the user could still be typing them, and not seen as whole sentences then. They get another check when they are finished.
    private readonly HashSet<string> _open = [];
    private readonly HashSet<(string, string)> _dismissed = [];

    public static AiRequest Request(AppSettings settings, string text, bool open = false) =>
        PromptBuilder.Build(settings, new WritingAction { Id = "live-check", Name = "Live check", Instruction = Instruction + (open ? StillWriting : ""), Model = ModelChoice.Quick }, text) with { Careful = true };

    /// <summary>The user went to a text box. What is already in it is only checked when they change it, or ask for it.</summary>
    public void Enter(string text)
    {
        _old.Clear();
        foreach (var (_, line, _) in Lines(text)) _old.Add(line);
    }

    /// <summary>The user asked to check everything in the box.</summary>
    public void CheckAll() => _old.Clear();

    /// <summary>The next paragraphs to send, one on each line, or null when there is nothing to check.</summary>
    public string? Next(string text)
    {
        var send = new List<string>();
        var size = 0;
        foreach (var (_, line, finished) in Lines(text))
        {
            if (!NeedsCheck(line, finished) || send.Contains(line)) continue;
            if (_alone.Contains(line))
            {
                if (send.Count == 0) return line;
                continue;
            }
            if (size + line.Length > MaxCharacters) break;
            send.Add(line);
            size += line.Length + 1;
        }
        return send.Count == 0 ? null : string.Join("\n", send);
    }

    /// <summary>Whether the last line of what <see cref="Next"/> returned is the one that the user may still be typing.</summary>
    public static bool IsOpen(string text, string sent) =>
        Lines(text).LastOrDefault() is { Finished: false, Text: { } last } && sent.Split('\n')[^1] == last;

    public bool Waiting(string text) => Lines(text).Any(l => _old.Contains(l.Text) && !_known.ContainsKey(l.Text) && IsText(l.Text, l.Finished));

    /// <summary>Whether something in the text was checked, and nothing that the user wrote still waits for it.</summary>
    public bool WasChecked(string text) => Next(text) is null && Lines(text).Any(l => _known.ContainsKey(l.Text));

    private bool NeedsCheck(string line, bool finished) => 
        !_old.Contains(line) && (!_known.ContainsKey(line) || (finished && _open.Contains(line))) && IsText(line, finished);

    /// <summary>A number or a link is not worth a request, and neither is a single word that the user may still be typing.</summary>
    private static bool IsText(string line, bool finished) => line.Length <= MaxCharacters && Word().Count(line) >= (finished ? 1 : 2);

    /// <summary>Takes in the corrected version of what <see cref="Next"/> returned.</summary>
    /// <param name="open">What <see cref="IsOpen"/> said about it.</param>
    public void Learn(string sent, string reply, bool open = false)
    {
        var lines = sent.Split('\n');
        // Any other control character would be a key press in the user's app.
        var now = reply.Trim().ReplaceLineEndings("\n").Split('\n').Select(l => string.Concat(l.Select(c => char.IsControl(c) ? ' ' : c))).ToArray();
        if (lines.Length == 1) now = [string.Join(" ", now)];
        if (now.Length != lines.Length)
        {
            // It is not clear what belongs to what, so each goes on its own.
            _alone.UnionWith(lines);
            return;
        }
        for (var i = 0; i < lines.Length; i++)
        {
            var corrected = Capitalize(Spaces().Replace(now[i].Trim(), " "));
            Remember(lines[i], Find(lines[i], corrected), open && i == lines.Length - 1 && !HasEnd(corrected));
        }
    }

    /// <summary>The answers don't always start a line with a capital letter, and that needs no AI.</summary>
    private static string Capitalize(string line) => SmallStart().Replace(line, m => m.Value.ToUpperInvariant());

    private static bool HasEnd(string line) => line.TrimEnd(' ', '"', '”', '\'', '’', ')') is [.., '.' or '!' or '?' or '…' or ':' or ';' or ','];

    private void Remember(string line, List<Suggestion> suggestions, bool open)
    {
        _alone.Remove(line);
        if (open) _open.Add(line);
        else _open.Remove(line);
        if (_known.TryAdd(line, suggestions)) _order.Enqueue(line);
        else _known[line] = suggestions;
        while (_order.Count > Remembered)
        {
            var oldest = _order.Dequeue();
            _known.Remove(oldest);
            _open.Remove(oldest);
        }
    }

    /// <summary>The suggestions for the text as it is now, with places in the whole text.</summary>
    public IReadOnlyList<Suggestion> For(string text) =>
        [.. Lines(text).SelectMany(l => _known.GetValueOrDefault(l.Text, []).Where(s => !_dismissed.Contains((s.Old, s.New))).Select(s => s with { Start = l.Start + s.Start }))];

    public void Dismiss(Suggestion suggestion) => _dismissed.Add((suggestion.Old, suggestion.New));

    /// <summary>The text with a suggestion in it. Its other suggestions stay, so that the paragraph is not sent again.</summary>
    public string Accept(string text, Suggestion accepted)
    {
        var changed = text[..accepted.Start] + accepted.New + text[(accepted.Start + accepted.Old.Length)..];
        var (start, line, _) = Lines(text).Last(l => l.Start <= accepted.Start);
        var at = accepted.Start - start;
        var difference = accepted.New.Length - accepted.Old.Length;
        var now = line[..at] + accepted.New + line[(at + accepted.Old.Length)..];
        Remember(now,
            [.. _known.GetValueOrDefault(line, []).Where(s => s.Start != at).Select(s => s.Start > at ? s with { Start = s.Start + difference } : s)],
            _open.Contains(line) && !HasEnd(now));
        return changed;
    }

    /// <summary>Finished says that the user went on to the next line.</summary>
    /// <remarks>Word also uses \f between pages and \a between the cells of a table.</remarks>
    private static IEnumerable<(int Start, string Text, bool Finished)> Lines(string text)
    {
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is not ('\n' or '\r' or '\v' or '\u2028' or '\f' or '\a')) continue;
            if (i > start) yield return (start, text[start..i], i < text.Length);
            start = i + 1;
        }
    }

    /// <summary>Turns the differences between a paragraph and its corrected version into suggestions.</summary>
    public static List<Suggestion> Find(string line, string corrected)
    {
        corrected = corrected.Trim();
        // In a short line, a capital letter and a period can already change every word.
        if (TextDiff.Compare(line, corrected, evenIfDifferent: IsClose(line.Trim(), corrected)) is not { } parts) return [];
        // Places where something changes: from, to, and what comes there. Changes with only a space or a comma between them are one.
        var changes = new List<(int From, int To, string New)>();
        var at = line.Length - line.TrimStart().Length;
        string? between = null; // What stayed the same since the last change, while it could still be part of that change.
        foreach (var part in parts)
        {
            if (part.Kind == DiffKind.Same)
            {
                between = changes.Count > 0 && !part.Text.Any(char.IsLetterOrDigit) ? part.Text : null;
                at += part.Text.Length;
                continue;
            }
            if (between is null) changes.Add((at, at, ""));
            var change = changes[^1];
            (change.To, change.New) = (at, change.New + between);
            if (part.Kind == DiffKind.Removed) change.To = at += part.Text.Length;
            else change.New += part.Text;
            changes[^1] = change;
            between = "";
        }

        JoinMoves(line, changes);

        var result = new List<Suggestion>();
        for (var i = 0; i < changes.Count; i++)
        {
            var (start, end, text) = changes[i];
            var earliest = i > 0 ? changes[i - 1].To : 0;
            // Something that is only added or removed shows, and is replaced, together with the word next to it.
            if (string.IsNullOrWhiteSpace(line[start..end]) || !text.Any(char.IsLetterOrDigit))
            {
                var left = start;
                while (left > earliest && char.IsWhiteSpace(line[left - 1])) left--;
                while (left > earliest && !char.IsWhiteSpace(line[left - 1])) left--;
                var found = !string.IsNullOrWhiteSpace(line[left..start]);
                if (found) (text, start) = (line[left..start] + text, left);
                // A change of only a space is seen between two words.
                if (!found || string.IsNullOrWhiteSpace(changes[i].New + line[changes[i].From..end]))
                {
                    var latest = i + 1 < changes.Count ? changes[i + 1].From : line.Length;
                    var right = end;
                    while (right < latest && char.IsWhiteSpace(line[right])) right++;
                    while (right < latest && !char.IsWhiteSpace(line[right])) right++;
                    (text, end) = (text + line[end..right], right);
                }
                // No word is left for it when the change before it already took that word.
                if (i > 0 && (string.IsNullOrWhiteSpace(line[start..end]) || string.IsNullOrWhiteSpace(text)))
                {
                    var last = changes[i - 1];
                    (start, text) = (last.From, last.New + line[last.To..start] + text);
                    if (result.Count > 0 && result[^1].Start >= start) result.RemoveAt(result.Count - 1);
                }
                changes[i] = (start, end, text);
            }
            // The same spaces on both sides need no replacing.
            while (end > start && text.Length > 0 && line[start] == text[0] && char.IsWhiteSpace(text[0])) (start, text) = (start + 1, text[1..]);
            while (end > start && text.Length > 0 && line[end - 1] == text[^1] && char.IsWhiteSpace(text[^1])) (end, text) = (end - 1, text[..^1]);
            var old = line[start..end];
            // U+FFFC stands for a picture or another object in the text.
            if (old.Length == 0 || text.Length == 0 || old.Contains('\uFFFC') || Plain(old) == Plain(text)) continue;
            result.Add(new(start, old, text));
        }
        return result;
    }

    /// <summary>A word that moved is one change, because accepting only half of it would leave it there twice, or not at all.</summary>
    private static void JoinMoves(string line, List<(int From, int To, string New)> changes)
    {
        const int farthest = 80;
        HashSet<string> Words(string text) => [.. Word().Matches(text.ToLowerInvariant()).Select(m => m.Value)];
        for (var i = 0; i < changes.Count; i++)
        {
            for (var j = changes.Count - 1; j > i; j--)
            {
                var (one, other) = (changes[i], changes[j]);
                if (other.To - one.From > farthest) continue;
                HashSet<string> goneHere = Words(line[one.From..one.To]), newHere = Words(one.New), goneThere = Words(line[other.From..other.To]), newThere = Words(other.New);
                if (!goneHere.Except(newHere).Intersect(newThere.Except(goneThere)).Any() && !newHere.Except(goneHere).Intersect(goneThere.Except(newThere)).Any()) continue;
                var text = one.New;
                for (var k = i + 1; k <= j; k++) text += line[changes[k - 1].To..changes[k].From] + changes[k].New;
                changes[i] = (one.From, other.To, text);
                changes.RemoveRange(i + 1, j - i);
                j = changes.Count;
            }
        }
    }

    /// <summary>Whether at most half of the letters differ, apart from capitals. Only for short lines.</summary>
    private static bool IsClose(string one, string other)
    {
        if (Math.Max(one.Length, other.Length) > 200) return false;
        (one, other) = (one.ToLowerInvariant(), other.ToLowerInvariant());
        var steps = Enumerable.Range(0, other.Length + 1).ToArray();
        for (var i = 1; i <= one.Length; i++)
        {
            var before = steps[0]++;
            for (var j = 1; j <= other.Length; j++)
                (before, steps[j]) = (steps[j], Math.Min(before + (one[i - 1] == other[j - 1] ? 0 : 1), Math.Min(steps[j], steps[j - 1]) + 1));
        }
        return steps[^1] * 2 <= Math.Max(one.Length, other.Length);
    }

    /// <summary>Whether two texts are the same, apart from the kind of quotes, dashes and spaces.</summary>
    public static bool IsSame(string one, string other) => one.Length == other.Length && Plain(one) == Plain(other);

    /// <summary>Curly or straight quotes and special spaces are a matter of taste. The number of spaces is not.</summary>
    private static string Plain(string text) =>
        Regex.Replace(text.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace('׳', '\'').Replace('״', '"').Replace('–', '-').Replace('—', '-'), @"\s", " ");

    [GeneratedRegex(@"(?<![\w/.@:-])\p{L}[\p{L}\p{M}'’׳״-]*(?![\w/@:])")]
    private static partial Regex Word();

    // Latin, Greek, Cyrillic and Armenian letters. Lines of code stay as they are, and so do names such as iPhone.
    [GeneratedRegex(@"^(?!.*(?:[{}=<>;]|\(\)))[\p{Ll}-[\u0590-\uFFFF]](?=[\p{Ll}'’]*(?:[\s,.!?:…]|$))")]
    private static partial Regex SmallStart();

    [GeneratedRegex("[ \u00A0]{2,}")]
    private static partial Regex Spaces();
}
