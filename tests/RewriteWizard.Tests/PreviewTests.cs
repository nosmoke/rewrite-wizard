using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class DiffTests
{
    private static string Show(string before, string after) => string.Concat(TextDiff.Compare(before, after)!
        .Select(p => p.Kind switch { DiffKind.Added => $"[+{p.Text}]", DiffKind.Removed => $"[-{p.Text}]", _ => p.Text }));

    [Theory]
    [InlineData("I has a cat", "I have a cat", "I [-has][+have] a cat")]
    [InlineData("same", "same", "same")]
    [InlineData("one two three four", "one red blue four", "one [-two three][+red blue] four")]
    [InlineData("Send it today", "Please send it today", "[-Send][+Please send] it today")]
    [InlineData("dont stop here now", "don't stop here now", "[-dont][+don't] stop here now")]
    [InlineData("אני הולך הביתה היום", "אני חוזר הביתה היום", "אני [-הולך][+חוזר] הביתה היום")]
    [InlineData("a line\r\nanother line", "a line\nanother line", "a line\nanother line")]
    [InlineData("great day 🎉", "great day 🚀", "great day [-🎉][+🚀]")]
    public void Marks_whole_words(string before, string after, string expected) => Assert.Equal(expected, Show(before, after));

    [Fact]
    public void Gives_up_when_little_is_left() => Assert.Null(TextDiff.Compare("Good morning everyone", "בוקר טוב לכולם"));

    [Fact]
    public void Gives_up_quickly_on_long_texts_that_differ_everywhere() =>
        Assert.Null(TextDiff.Compare(string.Join(' ', Enumerable.Range(0, 20_000)), string.Join(' ', Enumerable.Range(50_000, 20_000))));

    [Fact]
    public void Always_adds_up_to_both_texts()
    {
        var random = new Random(7);
        string[] words = ["a", "b", "c", "dog", "cat", ".", ",", "\n", "the"];
        for (var i = 0; i < 3000; i++)
        {
            string Text() => string.Join(random.Next(4) == 0 ? "" : " ", Enumerable.Range(0, random.Next(1, 14)).Select(_ => words[random.Next(words.Length)])).Trim();
            string before = Text(), after = Text();
            if (TextDiff.Compare(before, after) is not { } parts) continue;
            string Side(DiffKind leaveOut) => string.Concat(parts.Where(p => p.Kind != leaveOut).Select(p => p.Text));
            Assert.Equal(before, Side(DiffKind.Added));
            Assert.Equal(after, Side(DiffKind.Removed));
        }
    }
}

public class FollowUpTests
{
    private static readonly AppSettings Settings = new AppSettings().Normalize();
    private static WritingAction Rewrite => Settings.Actions.Single(a => a.Id == "rewrite");

    [Fact]
    public void Sends_the_result_and_the_wish_along()
    {
        var request = PromptBuilder.Build(Settings, Rewrite, "original", followUp: new("shorter", "the result", false));
        Assert.Contains("<selected_text>\noriginal\n</selected_text>", request.User);
        Assert.Contains("<previous_result>\nthe result\n</previous_result>", request.User);
        Assert.Contains("<change_request>\nshorter\n</change_request>", request.User);
        Assert.Contains("the change wins", request.System);
    }

    [Fact]
    public void Works_without_selected_text()
    {
        var request = PromptBuilder.Build(Settings, DefaultActions.Ask("a poem", false), "", followUp: new("longer", "roses", false));
        Assert.Contains("a poem", request.User);
        Assert.Contains("longer", request.User);
    }

    [Fact]
    public void Leaves_nothing_extra_in_a_first_request()
    {
        var request = PromptBuilder.Build(Settings, Rewrite, "original");
        Assert.DoesNotContain("previous_result", request.System + request.User);
        Assert.DoesNotContain("my_style", request.System + request.User);
    }
}

public class StyleTests
{
    private static AppSettings Settings() => new AppSettings { StyleSamples = "Hey team, quick one.", WordsToUse = "cheers", WordsToAvoid = "synergy" }.Normalize();

    [Theory]
    [InlineData("rewrite", true)]
    [InlineData("friendly", true)]
    [InlineData("proofread", false)]
    [InlineData("translate", false)]
    [InlineData("summary", false)]
    public void Only_writing_actions_sound_like_the_user(string id, bool expected)
    {
        var settings = Settings();
        var request = PromptBuilder.Build(settings, settings.Actions.Single(a => a.Id == id), "text");
        Assert.Equal(expected, request.User.Contains("Hey team") && request.User.Contains("cheers") && request.User.Contains("synergy"));
        Assert.Equal(expected, request.System.Contains("my_style"));
        // Claude Code reads the rules from a file, which must not hold the user's text.
        Assert.DoesNotContain("Hey team", request.System);
    }

    [Fact]
    public void Can_be_turned_off_for_an_action()
    {
        var settings = Settings();
        var action = settings.Actions.Single(a => a.Id == "rewrite");
        action.MyStyle = false;
        Assert.DoesNotContain("Hey team", PromptBuilder.Build(settings.Normalize(), action, "text").User);
    }

    [Fact]
    public void Settings_from_an_older_version_get_the_usual_choice()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var store = new SettingsStore(folder);
        File.WriteAllText(store.FilePath, """{"Actions":[{"Id":"proofread","Name":"A","Instruction":"b"},{"Id":"mine","Name":"C","Instruction":"d"}],"StyleSamples":null}""");
        var loaded = store.Load();
        // The last one is Reply, which is new to this file.
        Assert.Equal([false, true, true], loaded.Actions.Select(a => a.MyStyle!.Value));
        Assert.Equal("", loaded.StyleSamples);
        Directory.Delete(folder, true);
        Assert.True(store.Load().Actions.Single(a => a.Id == "rewrite").MyStyle);
    }
}
