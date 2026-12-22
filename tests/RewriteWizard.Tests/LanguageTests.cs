using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RewriteWizard.Core;

namespace RewriteWizard.Tests;

/// <summary>Reads the app's source files, so that no text can be added without its Hebrew.</summary>
public partial class LanguageTests
{
    private static readonly string Source = Path.Combine(Root(), "src");

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Directory.Build.props"))) folder = folder.Parent;
        return folder.FullName;
    }

    private static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(Source, pattern, SearchOption.AllDirectories)
        .Where(f => !Path.GetRelativePath(Source, f).Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin"));

    private static HashSet<string> InCode() => [.. Files("*.cs").SelectMany(f => Marked().Matches(File.ReadAllText(f)))
        .Select(m => JsonSerializer.Deserialize<string>(m.Groups[1].Value)!)];

    private static HashSet<string> InLayout()
    {
        string[] names = ["Text", "Content", "Header", "ToolTip", "Title", "AutomationProperties.Name"];
        return [.. Files("*.xaml").SelectMany(f => XDocument.Load(f, LoadOptions.PreserveWhitespace).Descendants().Attributes())
            .Where(a => names.Contains(a.Name.LocalName) && !a.Value.StartsWith('{') && a.Value.Any(char.IsAsciiLetter)).Select(a => a.Value)];
    }

    [Fact]
    public void Every_text_has_a_Hebrew_translation()
    {
        // Names that are the same in both languages.
        HashSet<string> same = ["Rewrite Wizard", "Claude", "ChatGPT", "Ctrl+Enter"];
        var needed = InCode().Concat(InLayout()).Concat(DefaultActions.Create().Select(a => a.Name)).Except(same).ToHashSet();
        Assert.True(needed.Count > 200, "The test does not find the texts.");
        Assert.Empty(needed.Except(Texts.AllHebrew.Keys));
        Assert.Empty(Texts.AllHebrew.Keys.Except(needed));
    }

    [Fact]
    public void Translations_are_Hebrew_and_keep_their_placeholders()
    {
        static string Values(string text) => string.Join(" ", Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Order());
        foreach (var (english, hebrew) in Texts.AllHebrew)
        {
            Assert.True(hebrew.Any(c => c is >= 'א' and <= 'ת'), hebrew);
            Assert.True(Values(english) == Values(hebrew), hebrew);
        }
    }

    [Fact]
    public void No_message_skips_the_translation() =>
        Assert.Empty(Files("*.cs").SelectMany(f => Skipped().Matches(File.ReadAllText(f)).Select(m => $"{Path.GetFileName(f)}: {m.Value}")));

    [Fact]
    public void The_language_follows_Windows_until_the_user_chooses()
    {
        CultureInfo hebrew = new("he-IL"), english = new("en-US");
        Assert.True(Texts.MeansHebrew(LanguageChoice.SameAsWindows, hebrew));
        Assert.False(Texts.MeansHebrew(LanguageChoice.SameAsWindows, english));
        Assert.True(Texts.MeansHebrew(LanguageChoice.Hebrew, english));
        Assert.False(Texts.MeansHebrew(LanguageChoice.English, hebrew));
    }

    [Fact]
    public void Built_in_actions_change_their_names_but_the_users_own_names_stay()
    {
        var actions = DefaultActions.Create();
        actions[1].Name = "My rewrite";
        actions.Add(new() { Name = "Proofread" });
        DefaultActions.TranslateNames(actions, hebrew: true);
        Assert.Equal("הגהה", actions[0].Name);
        Assert.Equal("My rewrite", actions[1].Name);
        Assert.Equal("Proofread", actions[^1].Name);
        DefaultActions.TranslateNames(actions, hebrew: false);
        Assert.Equal("Proofread", actions[0].Name);
        Assert.Equal("My rewrite", actions[1].Name);
    }

    [Fact]
    public void Release_notes_exist_in_both_languages()
    {
        var (english, hebrew) = (ReleaseNotes.BuiltIn(), ReleaseNotes.BuiltIn(hebrew: true));
        Assert.Equal(english.Select(n => n.Version), hebrew.Select(n => n.Version));
        Assert.All(english.Zip(hebrew), pair => Assert.Equal(pair.First.Lines.Select(l => l.Kind), pair.Second.Lines.Select(l => l.Kind)));
    }

    [GeneratedRegex(@"\bTr\(\s*(""(?:[^""\\]|\\.)*"")")]
    private static partial Regex Marked();

    // A message or a label that is given an English text directly.
    [GeneratedRegex(@"(?:new AiException|new InvalidOperationException|Notify|ShowMessage|ShowNote|ShowTest|ShowPlan|ShowAgain|\bTr)\(\$""[^""]*""|(?:AiException|InvalidOperationException|Notify|ShowMessage|ShowNote|ShowTest|ShowPlan|ShowAgain)\(""[^""]+""|(?:\.Text|Content|ToolTip) = \$?""[A-Za-z][^""]*""")]
    private static partial Regex Skipped();
}
