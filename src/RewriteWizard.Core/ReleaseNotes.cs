namespace RewriteWizard.Core;

public enum NoteKind { Heading, Bullet, Text }

public sealed record NoteLine(NoteKind Kind, string Text);

public sealed record ReleaseNote(string Version, IReadOnlyList<NoteLine> Lines);

/// <summary>Reads release notes written in simple Markdown.</summary>
public static class ReleaseNotes
{
    /// <summary>The notes of every version up to this one, newest first. They are built into the app.</summary>
    public static IReadOnlyList<ReleaseNote> BuiltIn(bool hebrew = false)
    {
        using var stream = typeof(ReleaseNotes).Assembly.GetManifestResourceStream(hebrew ? "CHANGELOG.he.md" : "CHANGELOG.md")!;
        using var reader = new StreamReader(stream);
        return ParseAll(reader.ReadToEnd());
    }

    public static IReadOnlyList<ReleaseNote> ParseAll(string changelog) =>
    [
        .. ("\n" + changelog.ReplaceLineEndings("\n")).Split("\n## ").Skip(1).Select(section =>
        {
            var parts = section.Split('\n', 2);
            return new ReleaseNote(parts[0].Trim(), Parse(parts.Length > 1 ? parts[1] : ""));
        }),
    ];

    public static IReadOnlyList<NoteLine> Parse(string markdown) =>
        [.. markdown.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(ParseLine)];

    private static NoteLine ParseLine(string line)
    {
        var kind = line.StartsWith('#') ? NoteKind.Heading
            : line.StartsWith("- ") || line.StartsWith("* ") ? NoteKind.Bullet : NoteKind.Text;
        var text = kind switch { NoteKind.Heading => line.TrimStart('#'), NoteKind.Bullet => line[2..], _ => line };
        return new(kind, text.Replace("**", "").Replace("`", "").Trim());
    }
}
