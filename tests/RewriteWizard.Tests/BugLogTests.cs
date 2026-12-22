using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace RewriteWizard.Tests;

/// <summary>Makes sure that every fixed bug has a test, and that nobody quietly removes one.</summary>
public class BugLogTests
{
    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static List<(string Version, string Problem, string Test)> Rows() =>
        [.. File.ReadAllLines(Path.Combine(Root(), "tests", "BUGS.md"))
            .Where(l => l.StartsWith('|')).Skip(2)
            .Select(l => l.Trim('|', ' ').Split('|', StringSplitOptions.TrimEntries))
            .Select(c => c.Length == 3 ? (c[0], c[1], c[2]) : throw new FormatException("A row in BUGS.md needs three columns: " + string.Join(" | ", c)))];

    [Fact]
    public void Every_listed_bug_has_its_test()
    {
        var tests = string.Join("\n", Directory.EnumerateFiles(Path.Combine(Root(), "tests"), "*.*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".cs" or ".ps1" && !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]")).Select(File.ReadAllText));
        Assert.NotEmpty(Rows());
        Assert.All(Rows(), row => Assert.True(
            tests.Contains($"Check(\"{row.Test}\"") || tests.Contains($"Check \"{row.Test}\"") || tests.Contains($" {row.Test}("),
            $"BUGS.md names a test that does not exist: {row.Test}"));
    }

    [Fact]
    public void Every_fix_in_the_release_notes_is_a_listed_bug()
    {
        var notes = File.ReadAllText(Path.Combine(Root(), "CHANGELOG.md")).ReplaceLineEndings("\n");
        foreach (Match section in Regex.Matches(notes, @"(?ms)^## (\S+)[^\n]*\n(.*?)(?=^## |\z)"))
        {
            var version = section.Groups[1].Value;
            var isFixed = Regex.Match(section.Groups[2].Value, @"(?ms)^### Fixed\n(.*?)(?=^### |\z)").Groups[1].Value;
            var fixes = Regex.Count(isFixed, @"(?m)^- ");
            var listed = Rows().Count(r => r.Version == version);
            Assert.True(listed >= fixes, $"Version {version} has {fixes} fixes in CHANGELOG.md, but {listed} rows in tests/BUGS.md.");
        }
    }
}
