using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class ShortcutTests
{
    [Theory]
    [InlineData("Ctrl+Shift+Space", "Ctrl+Shift+Space")]
    [InlineData("shift + control + 1", "Ctrl+Shift+1")]
    [InlineData("F9", "F9")]
    [InlineData("alt+`", "Alt+`")]
    public void Reads_and_writes(string text, string expected)
    {
        Assert.True(Shortcut.TryParse(text, out var shortcut));
        Assert.Equal(expected, shortcut!.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Ctrl")]
    [InlineData("A")]
    [InlineData("Shift+A")]
    [InlineData("Ctrl+C")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+F99")]
    [InlineData("Ctrl+ש")]
    public void Rejects(string? text) => Assert.False(Shortcut.TryParse(text, out _));

    [Fact]
    public void Finds_duplicates_written_differently() =>
        Assert.Equal(["Ctrl+Shift+1: One, Two"],
            Shortcut.FindDuplicates([("One", "Ctrl+Shift+1"), ("Two", "shift+ctrl+1"), ("Three", ""), ("Four", "")]));
}

public class TextToolsTests
{
    [Theory]
    [InlineData("שלום עולם", true)]
    [InlineData("1. \"שלום\" hello", true)]
    [InlineData("Hello שלום", false)]
    [InlineData("123 ...", false)]
    public void Detects_direction(string text, bool expected) => Assert.Equal(expected, TextTools.IsRightToLeft(text));

    [Theory]
    [InlineData("  helo \r\n", "hello", "  hello \r\n")]
    [InlineData("a\nb", "c\r\nd\n", "c\nd")]
    [InlineData("a\r\nb", "c\nd", "c\r\nd")]
    [InlineData("one line", "c\nd", "c\r\nd")]
    [InlineData("keep", "  ", "keep")]
    public void Fits_result(string original, string result, string expected) =>
        Assert.Equal(expected, TextTools.FitToOriginal(original, result));
}

public class SettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rw-test").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Saves_and_loads()
    {
        var store = new SettingsStore(_folder);
        var settings = store.Load();
        settings.Actions[0].Shortcut = "Ctrl+Alt+P";
        settings.Actions.Add(new WritingAction { Name = "הגהה", Instruction = "x" });
        store.Save(settings);
        var loaded = store.Load();
        Assert.Equal("Ctrl+Alt+P", loaded.Actions[0].Shortcut);
        Assert.Equal("הגהה", loaded.Actions[^1].Name);
    }

    [Fact]
    public void Survives_a_broken_file()
    {
        var store = new SettingsStore(_folder);
        File.WriteAllText(store.FilePath, "{ nope");
        Assert.NotEmpty(store.Load().Actions);
        Assert.True(File.Exists(store.FilePath + ".broken"));
    }

    [Fact]
    public void Survives_nulls()
    {
        var store = new SettingsStore(_folder);
        File.WriteAllText(store.FilePath, """{"Actions":[null,{"Name":"A","Instruction":"b","Shortcut":null}],"QuickModel":null}""");
        var loaded = store.Load();
        Assert.Equal(["A", "Reply"], loaded.Actions.Select(a => a.Name));
        Assert.Equal("", loaded.Actions[0].Shortcut);
        Assert.Equal(AppSettings.DefaultQuickModel, loaded.QuickModel);
    }

    [Fact]
    public void Default_shortcuts_are_valid_and_unique()
    {
        var s = new AppSettings();
        Assert.All(s.Actions.Where(a => a.Shortcut != ""), a => Assert.True(Shortcut.TryParse(a.Shortcut, out _)));
        Assert.Empty(Shortcut.FindDuplicates([("Menu", s.MenuShortcut), .. s.Actions.Select(a => (a.Name, a.Shortcut))]));
        Assert.Contains(s.Actions, a => a.Name == "AI prompt");
    }
}

public class PromptTests
{
    [Fact]
    public void Fills_in_languages_but_not_inside_the_selection()
    {
        var settings = new AppSettings();
        var request = PromptBuilder.Build(settings, settings.Actions.Single(a => a.Id == "translate"), "about {language1}");
        Assert.Contains("mainly in English, translate it into Hebrew", request.User);
        Assert.Contains("about {language1}", request.User);
        Assert.Equal(AppSettings.DefaultStrongModel, request.Model);
    }

    [Fact]
    public void Refuses_huge_selections() => Assert.Throws<AiException>(() =>
        PromptBuilder.Build(new(), DefaultActions.Ask("x", true), new string('a', PromptBuilder.MaxCharacters + 1)));
}

public class ClaudeCodeTests
{
    [Fact]
    public void Reads_result() => Assert.Equal("שלום", ClaudeCodeClient.ReadResult("""{"is_error":false,"result":"שלום"}""", ""));

    [Theory]
    [InlineData("""{"is_error":true,"result":"Not logged in · Please run /login"}""", "", "not signed in")]
    [InlineData("""{"is_error":true,"result":"Limit reached"}""", "", "Limit reached")]
    [InlineData("", "error: unknown option '--safe-mode'", "too old")]
    [InlineData("[]", "", "stopped without")]
    public void Explains_failures(string output, string errors, string expected) =>
        Assert.Contains(expected, Assert.Throws<AiException>(() => ClaudeCodeClient.ReadResult(output, errors)).Message);

    [Fact]
    public async Task Passes_text_through_and_hides_api_keys()
    {
        if (OperatingSystem.IsWindows()) return; // Uses a shell script as a stand-in.
        var folder = Directory.CreateTempSubdirectory("rw-cc").FullName;
        var fake = Path.Combine(folder, "claude");
        File.WriteAllText(fake, "#!/bin/sh\ntext=$(cat)\nprintf '{\"is_error\":false,\"result\":\"%s|%s\"}' \"$text\" \"$ANTHROPIC_API_KEY\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "secret");
        try
        {
            var result = await new ClaudeCodeClient(fake, Path.Combine(folder, "work"))
                .CompleteAsync(new("claude-haiku-5-5", "s", "שלום", true), null, default);
            Assert.Equal("שלום|", result);
            Assert.Empty(Directory.GetFiles(Path.Combine(folder, "work")));
        }
        finally { Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null); Directory.Delete(folder, true); }
    }
}
