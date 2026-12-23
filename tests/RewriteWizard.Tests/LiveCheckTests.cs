using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class LiveCheckTests
{
    private static string Put(string line, string corrected)
    {
        foreach (var s in LiveCheck.Find(line, corrected).AsEnumerable().Reverse())
        {
            Assert.Equal(s.Old, line.Substring(s.Start, s.Old.Length));
            line = line[..s.Start] + s.New + line[(s.Start + s.Old.Length)..];
        }
        return line;
    }

    [Theory]
    [InlineData("A line with a mistke here.", "A line with a mistake here.", "mistke>mistake")]
    [InlineData("  I has two dog", "I have two dogs", "has>have|dog>dogs")]
    [InlineData("Hello how are you", "Hello, how are you?", "Hello>Hello,|you>you?")]
    [InlineData("We went to the the shop", "We went to the shop", "the the>the")]
    [InlineData("shop is open", "The shop is open", "shop>The shop")]
    [InlineData("I will go shop today", "I will go to the shop today", "go>go to the")]
    [InlineData("really we agree", "We agree", "really we>We")]
    [InlineData("This bad English is.", "This is bad English.", "bad English is>is bad English")]
    [InlineData("i know where is it and i has a dog", "I know where it is and I have a dog", "i>I|is it>it is|i has>I have")]
    [InlineData("see how it looks like", "see how it looks.", "looks like>looks.")]
    [InlineData("alot of work", "a lot of work", "alot>a lot")]
    [InlineData("שלום אני הולכת לבית ספר מחר", "שלום, אני הולכת לבית הספר מחר", "שלום>שלום,|ספר>הספר")]
    [InlineData("It's “fine” as it is", "It’s \"fine\" as it is", "")]
    [InlineData("Nothing wrong here.", "Nothing wrong here.", "")]
    public void Differences_become_suggestions(string line, string corrected, string expected) =>
        Assert.Equal(expected, string.Join("|", LiveCheck.Find(line, corrected).Select(s => s.Old + ">" + s.New)));

    [Theory]
    [InlineData("i dont no were she go yesterday , but its ok", "I don't know where she went yesterday, but it's OK.")]
    [InlineData("the the cat sat sat on on mat", "The cat sat on the mat.")]
    [InlineData("a b c d e f", "b a c e d f g")]
    [InlineData("one  two   three", "One two, three.")]
    [InlineData("word , another word", "Word, another word")]
    public void All_suggestions_together_give_the_corrected_text(string line, string corrected) => Assert.Equal(corrected, Put(line, corrected));

    [Fact]
    public void Any_corrected_text_can_be_reached_and_suggestions_never_overlap()
    {
        var random = new Random(7);
        string[] words = ["we", "go", "to", "the", "shop,", "today.", "\"yes\"", "a", "b", "-", "it's", "ok"];
        for (var i = 0; i < 3000; i++)
        {
            string Text() => string.Join(" ", Enumerable.Range(0, random.Next(4, 9)).Select(_ => words[random.Next(words.Length)]));
            var line = Text();
            var corrected = line.Split(' ').ToList();
            for (var n = random.Next(1, 4); n > 0; n--)
            {
                var at = random.Next(corrected.Count);
                if (random.Next(3) == 0 && corrected.Count > 3) corrected.RemoveAt(at);
                else if (random.Next(2) == 0) corrected.Insert(at, words[random.Next(words.Length)]);
                else corrected[at] = words[random.Next(words.Length)];
            }
            var goal = string.Join(" ", corrected);
            if (TextDiff.Compare(line, goal) is null) continue;
            var end = 0;
            foreach (var s in LiveCheck.Find(line, goal))
            {
                Assert.True(s.Start >= end, $"overlap in '{line}' > '{goal}'");
                end = s.Start + s.Old.Length;
            }
            Assert.True(goal == Put(line, goal), $"{line} > {goal} gave {Put(line, goal)}");
        }
    }

    [Fact]
    public void Only_paragraphs_that_the_user_changed_are_sent_and_only_once()
    {
        var check = new LiveCheck();
        check.Enter("An old paragraph.\r\nAnother old one.");
        Assert.Null(check.Next("An old paragraph.\r\nAnother old one."));
        Assert.True(check.Waiting("An old paragraph.\r\nAnother old one."));
        const string text = "An old paragraph.\r\nAnother new one with a mistke.\r\n\r\nThird one are new.\r\nAnother new one with a mistke.";
        Assert.Equal("Another new one with a mistke.\nThird one are new.", check.Next(text));
        check.Learn(check.Next(text)!, "Another new one with a mistake.\nThird one is new.");
        Assert.Null(check.Next(text));
        var found = check.For(text);
        Assert.Equal(["mistke", "are", "mistke"], found.Select(s => text.Substring(s.Start, s.Old.Length)));
        check.CheckAll();
        Assert.Equal("An old paragraph.", check.Next(text));
    }

    [Theory]
    [InlineData("I'm  not sure yet what to do here", "I'm not sure yet what to do here.", "I'm  not>I'm not|here>here.")]
    [InlineData("one  space   too many.", "one  space   too many.", "one  space>one space|too>too")]
    [InlineData("  An indent and one space.", "An indent and one space.", "")]
    public void Double_spaces_are_a_mistake(string line, string reply, string expected)
    {
        var check = new LiveCheck();
        check.Learn(line, reply);
        var fixedLine = line;
        foreach (var s in check.For(line).Reverse()) fixedLine = fixedLine[..s.Start] + s.New + fixedLine[(s.Start + s.Old.Length)..];
        Assert.Equal(expected.Length > 0, check.For(line).Count > 0);
        Assert.DoesNotContain("  ", fixedLine.TrimStart());
        if (!reply.Contains("  ") && expected.Length > 0) Assert.Equal(expected, string.Join("|", check.For(line).Select(s => s.Old + ">" + s.New)));
    }

    [Theory]
    [InlineData("hello", "Hello.", "hello>Hello.")]
    [InlineData("testing 123", "Testing 123.", "testing>Testing|123>123.")]
    [InlineData("helo wrld", "Hello, world!", "helo wrld>Hello, world!")]
    [InlineData("what is it", "What is it?", "what>What|it>it?")]
    [InlineData("what is the time", "I can't see a clock from here.", "")]
    public void A_short_line_gets_suggestions_even_when_every_word_changes(string line, string corrected, string expected) =>
        Assert.Equal(expected, string.Join("|", LiveCheck.Find(line, corrected).Select(s => s.Old + ">" + s.New)));

    [Fact]
    public void A_single_word_is_checked_once_its_line_is_finished()
    {
        Assert.Null(new LiveCheck().Next("hel"));
        Assert.Equal("hello", new LiveCheck().Next("hello\n"));
        Assert.Equal("hello\nhow are you", new LiveCheck().Next("hello\r\nhow are you"));
        Assert.Null(new LiveCheck().Next("https://example.com\n4580 1234\n"));
    }

    // What people really wrote, and how it should come out.
    [Theory]
    [InlineData("I'm writing amn email here|this is good|I guess good this iss|now look|i cant loook|this is bad stuff|me not understand",
        "I'm writing an email here.|This is good.|I guess this is good.|Now look.|I can't look.|This is bad stuff.|I don't understand.")]
    [InlineData("why|why not|no this is not|im checking the roof for a leek|there was no leak in the rooof so it is ok now and i think that it can be handled properly without any probless at all",
        "Why?|Why not?|No, this is not.|I'm checking the roof for a leak.|There was no leak in the roof, so it is OK now, and I think that it can be handled properly without any problems at all.")]
    public void Every_line_of_a_real_text_comes_out_as_it_was_answered(string text, string answer)
    {
        (text, answer) = (text.Replace('|', '\n') + "\n", answer.Replace('|', '\n') + "\n");
        var check = new LiveCheck();
        check.Learn(check.Next(text)!, answer);
        Assert.Equal(answer, AcceptAll(check, text));
        Assert.Null(check.Next(answer));
    }

    private static string AcceptAll(LiveCheck check, string text)
    {
        foreach (var s in check.For(text).Reverse()) text = check.Accept(text, s);
        return text;
    }

    [Fact]
    public void A_line_that_was_checked_while_typing_is_checked_again_once_it_is_finished()
    {
        var check = new LiveCheck();
        var text = "i cant loook";
        var sent = check.Next(text)!;
        Assert.True(LiveCheck.IsOpen(text, sent));
        check.Learn(sent, "i can't look", open: true);
        Assert.Null(check.Next(text));

        text += "\nme not understand";
        Assert.False(check.WasChecked(text));
        sent = check.Next(text)!;
        Assert.Equal("i cant loook\nme not understand", sent);
        check.Learn(sent, "I can't look.\nme not understand", LiveCheck.IsOpen(text, sent));
        Assert.Null(check.Next(text));
        text += "\n";
        Assert.Equal("me not understand", check.Next(text));
        Assert.False(LiveCheck.IsOpen(text, "me not understand"));
        check.Learn("me not understand", "I don't understand.");
        Assert.Null(check.Next(text));
        text = AcceptAll(check, text);
        Assert.Equal("I can't look.\nI don't understand.\n", text);
        Assert.Null(check.Next(text));
    }

    [Fact]
    public void A_whole_sentence_is_not_sent_twice()
    {
        var check = new LiveCheck();
        check.Learn("this is good", "This is good.", open: true);
        Assert.Null(check.Next("this is good\n"));
        // An accepted correction isn't sent either, unless it still had no end.
        Assert.Null(check.Next(AcceptAll(check, "this is good") + "\n"));
        check.Learn("we wantd to", "we wanted to", open: true);
        Assert.Equal("We wanted to", check.Next(AcceptAll(check, "we wantd to") + "\n"));
    }

    [Theory]
    [InlineData("i cant loook", "i can't look", "I can't look")]
    [InlineData("i'm here.", "i'm here.", "I'm here.")]
    [InlineData("why", "why", "Why")]
    [InlineData("there was no leak in the rooof", "there was no leak in the roof.", "There was no leak in the roof.")]
    [InlineData("étais là", "étais là.", "Étais là.")]
    [InlineData("i) one more", "i) one more", "i) one more")]
    [InlineData("iPhone is here.", "iPhone is here.", "iPhone is here.")]
    [InlineData("- milk and eggs", "- milk and eggs", "- milk and eggs")]
    [InlineData("var total = 5;", "var total = 5;", "var total = 5;")]
    [InlineData("example.com is down.", "example.com is down.", "Example.com is down.")]
    [InlineData("שלום לכולם", "שלום לכולם", "שלום לכולם")]
    public void A_line_starts_with_a_capital_even_when_the_answer_does_not(string line, string reply, string expected)
    {
        var check = new LiveCheck();
        check.Learn(line, reply);
        Assert.Equal(expected, AcceptAll(check, line));
    }

    [Fact]
    public void Only_a_line_that_is_still_being_typed_may_stay_unfinished()
    {
        var settings = new AppSettings().Normalize();
        Assert.Contains("still be typing", LiveCheck.Request(settings, "some text", open: true).User);
        Assert.DoesNotContain("still be typing", LiveCheck.Request(settings, "some text").User);
        Assert.True(LiveCheck.Request(settings, "some text").Careful);
    }

    [Fact]
    public void A_correction_never_presses_enter_or_tab()
    {
        foreach (var gap in new[] { "\n", "\r\n", "\r", "\v", "\t", "\u2028", "\u0085" })
        {
            var check = new LiveCheck();
            check.Learn("see you tommorow at nine", $"See you{gap}tomorrow at{gap}nine.");
            Assert.NotEmpty(check.For("see you tommorow at nine"));
            Assert.All(check.For("see you tommorow at nine"), s => Assert.DoesNotContain(s.New, char.IsControl));
            Assert.All(check.For("see you tommorow at nine"), s => Assert.DoesNotContain('\u2028', s.New));
        }
    }

    [Fact]
    public void Pages_and_table_cells_of_word_are_paragraphs_of_their_own()
    {
        var check = new LiveCheck();
        const string text = "first cell here\r\asecond cell here\r\a\r\fa new page\r";
        Assert.Equal("first cell here\nsecond cell here\na new page", check.Next(text));
        check.Learn(check.Next(text)!, "First cell here\nSecond cell here\nA new page");
        Assert.Equal("First cell here\r\aSecond cell here\r\a\r\fA new page\r", AcceptAll(check, text));
    }

    [Theory]
    [InlineData("I can't \"wait\"", "I can’t “wait”", true)]
    [InlineData("I can't", "I cant", false)]
    [InlineData("one two", "two one", false)]
    public void Curly_quotes_from_the_other_app_count_as_the_same_text(string typed, string shown, bool same) => Assert.Equal(same, LiveCheck.IsSame(typed, shown));

    [Fact]
    public void It_is_known_whether_a_text_was_checked()
    {
        var check = new LiveCheck();
        const string text = "This one is fine.\nhello\n";
        Assert.False(check.WasChecked(""));
        Assert.False(check.WasChecked(text));
        check.Learn("This one is fine.", "This one is fine.");
        Assert.False(check.WasChecked(text));
        check.Learn("hello", "hello");
        Assert.True(check.WasChecked(text));
        Assert.False(check.WasChecked(text + "A new line."));
    }

    [Fact]
    public void The_request_asks_for_capitals_punctuation_and_grammar()
    {
        var request = LiveCheck.Request(new AppSettings().Normalize(), "some text").User;
        foreach (var kind in new[] { "spelling", "grammar", "word order", "punctuation", "capital letters", "spaces" }) Assert.Contains(kind, request);
    }

    [Fact]
    public void Accepting_keeps_the_other_suggestions_without_a_new_request()
    {
        var check = new LiveCheck();
        const string text = "First line.\nI has two dog and a mistke.";
        check.Learn(check.Next(text)!, "First line.\nI have two dogs and a mistake.");
        var changed = check.Accept(text, check.For(text)[0]);
        Assert.Equal("First line.\nI have two dog and a mistke.", changed);
        Assert.Null(check.Next(changed));
        Assert.Equal(["dog", "mistke"], check.For(changed).Select(s => changed.Substring(s.Start, s.Old.Length)));
        check.Dismiss(check.For(changed)[0]);
        Assert.Equal("mistke", Assert.Single(check.For(changed)).Old);
        changed = check.Accept(changed, check.For(changed)[0]);
        Assert.Empty(check.For(changed));
        Assert.Null(check.Next(changed));
    }

    [Fact]
    public void An_answer_with_other_lines_is_not_mixed_up()
    {
        var check = new LiveCheck();
        const string text = "First one here.\nSecond one here.";
        check.Learn(text, "First one here. Second one here.");
        Assert.Empty(check.For(text));
        Assert.Equal("First one here.", check.Next(text));
        check.Learn("First one here.", "The first one\nis here.");
        Assert.Equal("Second one here.", check.Next(text));
    }

    [Theory]
    [InlineData("word")]
    [InlineData("https://example.com/some/page and")]
    [InlineData("4580 1234 5678 9012")]
    [InlineData("someone@example.com")]
    [InlineData("")]
    public void Short_texts_numbers_and_addresses_are_not_sent(string text) => Assert.Null(new LiveCheck().Next(text));

    [Fact]
    public void A_long_text_goes_in_parts_and_a_paragraph_that_is_too_long_stays()
    {
        var check = new LiveCheck();
        var paragraphs = Enumerable.Range(0, 9).Select(i => $"Part {(char)('a' + i)} " + string.Concat(Enumerable.Repeat("word ", 180)) + "end.").ToList();
        paragraphs.Insert(3, string.Concat(Enumerable.Repeat("long ", 1000)));
        var text = string.Join("\n", paragraphs);
        var rounds = 0;
        while (check.Next(text) is { } part)
        {
            Assert.InRange(part.Length, 1, LiveCheck.MaxCharacters + 1);
            check.Learn(part, part);
            Assert.True(++rounds < 9);
        }
        Assert.Equal(3, rounds);
    }

    [Fact]
    public void The_request_uses_the_quick_model_and_keeps_the_text_out_of_the_rules()
    {
        var settings = new AppSettings { StyleSamples = "my own samples" }.Normalize();
        var request = LiveCheck.Request(settings, "Some text with a mistke.");
        Assert.Equal(settings.QuickModel, request.Model);
        Assert.DoesNotContain("mistke", request.System);
        Assert.DoesNotContain("my own samples", request.User);
        Assert.Contains("exactly as many lines", request.User);
    }
}
