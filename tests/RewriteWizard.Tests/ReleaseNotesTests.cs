using System.Xml.Linq;
using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class ReleaseNotesTests
{
    [Fact]
    public void Splits_versions_and_lines()
    {
        var notes = ReleaseNotes.ParseAll("# Release notes\r\n\r\nIntro\r\n\r\n## 0.2.0\r\n\r\nHello.\r\n\r\n### New\r\n\r\n- One **bold** `thing`\r\n\r\n## 0.1.0\r\n- First\r\n");
        Assert.Equal(["0.2.0", "0.1.0"], notes.Select(n => n.Version));
        Assert.Equal(
            [new(NoteKind.Text, "Hello."), new(NoteKind.Heading, "New"), new(NoteKind.Bullet, "One bold thing")], notes[0].Lines);
    }

    [Fact]
    public void The_app_carries_the_notes_of_its_own_version()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Directory.Build.props"))) folder = folder.Parent;
        var version = XDocument.Load(Path.Combine(folder.FullName, "Directory.Build.props")).Descendants("Version").Single().Value;
        var newest = ReleaseNotes.BuiltIn()[0];
        Assert.Equal(version, newest.Version);
        Assert.Contains(newest.Lines, l => l.Kind == NoteKind.Bullet);
    }
}
