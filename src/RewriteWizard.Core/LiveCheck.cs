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
        "Correct clear mistakes in spelling, grammar and punctuation. Change nothing else: keep the wording, the tone, names, links and "
        + "code as they are. The user may still be writing, so leave an unfinished last sentence unfinished. Keep every line break, so "
        + "that the result has exactly as many lines as the text. Write in the same language as the original text. If there are no "
        + "mistakes, return the text unchanged.";

    // For each paragraph, what was found in it. An empty list means that it is fine, or was there before the user began.
    private readonly Dictionary<string, List<Suggestion>> _known = [];
    private readonly Queue<string> _order = [];
    private readonly HashSet<string> _old = [];
    private readonly HashSet<string> _alone = [];
    private readonly HashSet<(string, string)> _dismissed = [];

    public static AiRequest Request(AppSettings settings, string text) =>
        PromptBuilder.Build(settings, new WritingAction { Id = "live-check", Name = "Live check", Instruction = Instruction, Model = ModelChoice.Quick }, text);

    /// <summary>The user went to a text box. What is already in it is only checked when they change it, or ask for it.</summary>
    public void Enter(string text)
    {
        _old.Clear();
        foreach (var (_, line) in Lines(text)) _old.Add(line);
    }

    /// <summary>The user asked to check everything in the box.</summary>
    public void CheckAll() => _old.Clear();

    /// <summary>The next paragraphs to send, one on each line, or null when there is nothing to check.</summary>
    public string? Next(string text)
    {
        var send = new List<string>();
        var size = 0;
        foreach (var (_, line) in Lines(text))
        {
            if (!NeedsCheck(line) || send.Contains(line)) continue;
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

    public bool Waiting(string text) => Lines(text).Any(l => _old.Contains(l.Text) && !_known.ContainsKey(l.Text) && IsText(l.Text));

    private bool NeedsCheck(string line) => !_old.Contains(line) && !_known.ContainsKey(line) && IsText(line);

    /// <summary>A single word, a number or a link is not worth a request.</summary>
    private static bool IsText(string line) => line.Length <= MaxCharacters && Word().Count(line) >= 2;

    /// <summary>Takes in the corrected version of what <see cref="Next"/> returned.</summary>
    public void Learn(string sent, string reply)
    {
        var lines = sent.Split('\n');
        var now = reply.Trim().ReplaceLineEndings("\n").Split('\n');
        if (lines.Length == 1) now = [string.Join(" ", now)];
        if (now.Length != lines.Length)
        {
            // It is not clear what belongs to what, so each goes on its own.
            _alone.UnionWith(lines);
            return;
        }
        for (var i = 0; i < lines.Length; i++) Remember(lines[i], Find(lines[i], now[i]));
    }

    private void Remember(string line, List<Suggestion> suggestions)
    {
        _alone.Remove(line);
        if (_known.TryAdd(line, suggestions)) _order.Enqueue(line);
        else _known[line] = suggestions;
        while (_order.Count > Remembered) _known.Remove(_order.Dequeue());
    }

    /// <summary>The suggestions for the text as it is now, with places in the whole text.</summary>
    public IReadOnlyList<Suggestion> For(string text) =>
        [.. Lines(text).SelectMany(l => _known.GetValueOrDefault(l.Text, []).Where(s => !_dismissed.Contains((s.Old, s.New))).Select(s => s with { Start = l.Start + s.Start }))];

    public void Dismiss(Suggestion suggestion) => _dismissed.Add((suggestion.Old, suggestion.New));

    /// <summary>The text with a suggestion in it. Its other suggestions stay, so that the paragraph is not sent again.</summary>
    public string Accept(string text, Suggestion accepted)
    {
        var changed = text[..accepted.Start] + accepted.New + text[(accepted.Start + accepted.Old.Length)..];
        var (start, line) = Lines(text).Last(l => l.Start <= accepted.Start);
        var at = accepted.Start - start;
        var difference = accepted.New.Length - accepted.Old.Length;
        Remember(line[..at] + accepted.New + line[(at + accepted.Old.Length)..],
            [.. _known.GetValueOrDefault(line, []).Where(s => s.Start != at).Select(s => s.Start > at ? s with { Start = s.Start + difference } : s)]);
        return changed;
    }

    private static IEnumerable<(int Start, string Text)> Lines(string text)
    {
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is not ('\n' or '\r' or '\v' or '\u2028')) continue;
            if (i > start) yield return (start, text[start..i]);
            start = i + 1;
        }
    }

    /// <summary>Turns the differences between a paragraph and its corrected version into suggestions.</summary>
    public static List<Suggestion> Find(string line, string corrected)
    {
        if (TextDiff.Compare(line, corrected.Trim()) is not { } parts) return [];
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

        var result = new List<Suggestion>();
        for (var i = 0; i < changes.Count; i++)
        {
            var (start, end, text) = changes[i];
            var earliest = i > 0 ? changes[i - 1].To : 0;
            // Something that is only added or removed shows, and is replaced, together with the word next to it.
            if (string.IsNullOrWhiteSpace(line[start..end]) || string.IsNullOrWhiteSpace(text))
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

    /// <summary>Curly or straight quotes and special spaces are a matter of taste.</summary>
    private static string Plain(string text) =>
        Regex.Replace(text.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace('׳', '\'').Replace('״', '"').Replace('–', '-').Replace('—', '-'), @"\s+", " ");

    [GeneratedRegex(@"(?<![\w/.@:-])\p{L}[\p{L}\p{M}'’׳״-]*(?![\w/@:])")]
    private static partial Regex Word();
}
