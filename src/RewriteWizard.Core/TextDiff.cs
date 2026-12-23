using System.Text.RegularExpressions;

namespace RewriteWizard.Core;

public enum DiffKind { Same, Added, Removed }

public sealed record DiffPart(DiffKind Kind, string Text);

/// <summary>Finds the words that were added and removed.</summary>
public static partial class TextDiff
{
    /// <summary>Beyond this many changed words, marking them no longer helps, and finding them takes long.</summary>
    private const int MostChanges = 3000;

    /// <summary>Returns null when the texts have too little in common, as after a translation.</summary>
    /// <param name="evenIfDifferent">Compares them anyway.</param>
    public static IReadOnlyList<DiffPart>? Compare(string before, string after, bool evenIfDifferent = false)
    {
        if (Steps(before, after) is not { } steps) return null;
        var parts = Tidy(steps);
        int Letters(DiffKind kind) => parts.Where(p => p.Kind == kind).Sum(p => p.Text.Count(char.IsLetterOrDigit));
        int same = 2 * Letters(DiffKind.Same), all = same + Letters(DiffKind.Added) + Letters(DiffKind.Removed);
        return !evenIfDifferent && all > 0 && same < 0.3 * all ? null : parts;
    }

    /// <summary>How many places changed. Null when the texts have too little in common.</summary>
    public static int? Count(string before, string after)
    {
        if (Compare(before, after) is not { } parts) return null;
        var count = 0;
        for (var i = 0; i < parts.Count; i++)
            if (parts[i].Kind != DiffKind.Same && (i == 0 || parts[i - 1].Kind == DiffKind.Same)) count++;
        return count;
    }

    /// <summary>Every step from one text to the other, word by word. Null when that would take too long.</summary>
    internal static IReadOnlyList<(DiffKind Kind, string Word)>? Steps(string before, string after)
    {
        var old = Words(before);
        var now = Words(after);
        int start = 0, end = 0;
        while (start < old.Length && start < now.Length && old[start] == now[start]) start++;
        while (end < old.Length - start && end < now.Length - start && old[^(end + 1)] == now[^(end + 1)]) end++;
        return Path(old[start..^end], now[start..^end]) is not { } middle ? null
            : [.. old[..start].Select(w => (DiffKind.Same, w)), .. middle, .. old[^end..].Select(w => (DiffKind.Same, w))];
    }

    private static string[] Words(string text) => [.. Word().Matches(text.Trim().ReplaceLineEndings("\n")).Select(m => m.Value)];

    /// <summary>The shortest list of steps from one text to the other (Myers, "An O(ND) Difference Algorithm").</summary>
    private static List<(DiffKind Kind, string Word)>? Path(string[] old, string[] now)
    {
        var most = Math.Min(old.Length + now.Length, MostChanges);
        var reach = new int[2 * most + 3];
        var history = new List<int[]>();
        for (var changes = 0; changes <= most; changes++)
        {
            // Only the part that this round can still read is kept.
            history.Add(reach[(most + 1 - changes)..(most + 2 + changes)]);
            for (var line = -changes; line <= changes; line += 2)
            {
                var add = line == -changes || (line != changes && reach[most + line] < reach[most + 2 + line]);
                var x = add ? reach[most + 2 + line] : reach[most + line] + 1;
                var y = x - line;
                while (x < old.Length && y < now.Length && old[x] == now[y]) { x++; y++; }
                reach[most + 1 + line] = x;
                if (x >= old.Length && y >= now.Length) return Walk(old, now, history);
            }
        }
        return null;
    }

    private static List<(DiffKind, string)> Walk(string[] old, string[] now, List<int[]> history)
    {
        var steps = new List<(DiffKind, string)>();
        int x = old.Length, y = now.Length;
        for (var changes = history.Count - 1; changes > 0; changes--)
        {
            var reach = history[changes];
            int At(int line) => reach[changes + line];
            var line = x - y;
            var add = line == -changes || (line != changes && At(line - 1) < At(line + 1));
            var from = add ? line + 1 : line - 1;
            int fromX = At(from), fromY = fromX - from;
            // After the one change of this round, both texts ran on in step.
            var (nextX, nextY) = add ? (fromX, fromY + 1) : (fromX + 1, fromY);
            while (x > nextX && y > nextY)
            {
                steps.Add((DiffKind.Same, old[--x]));
                y--;
            }
            steps.Add(add ? (DiffKind.Added, now[--y]) : (DiffKind.Removed, old[--x]));
        }
        while (x > 0) steps.Add((DiffKind.Same, old[--x]));
        steps.Reverse();
        return steps;
    }

    /// <summary>Joins neighbors, puts removed words before added ones, and does not stop a change at a lone space.</summary>
    private static List<DiffPart> Tidy(IEnumerable<(DiffKind Kind, string Word)> steps)
    {
        var parts = new List<DiffPart>();
        string same = "", removed = "", added = "";
        void Changed()
        {
            if (removed.Length > 0) parts.Add(new(DiffKind.Removed, removed));
            if (added.Length > 0) parts.Add(new(DiffKind.Added, added));
            removed = added = "";
        }
        foreach (var (kind, word) in steps)
        {
            if (kind == DiffKind.Same)
            {
                same += word;
                continue;
            }
            if (same.Length > 0)
            {
                var gap = removed.Length > 0 && added.Length > 0 && same.All(c => c is ' ' or '\t' or '\u00A0');
                if (gap) (removed, added) = (removed + same, added + same);
                else
                {
                    Changed();
                    parts.Add(new(DiffKind.Same, same));
                }
                same = "";
            }
            if (kind == DiffKind.Removed) removed += word;
            else added += word;
        }
        Changed();
        if (same.Length > 0) parts.Add(new(DiffKind.Same, same));
        return parts;
    }

    // A word with its inner apostrophes, a stretch of spaces, a line break, or one other character.
    [GeneratedRegex(@"\w+(?:['’׳״""]\w+)*|[^\S\n]+|\n|[\uD800-\uDBFF][\uDC00-\uDFFF]|.", RegexOptions.Singleline)]
    private static partial Regex Word();
}
