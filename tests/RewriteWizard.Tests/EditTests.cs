using System.Text;
using System.Text.RegularExpressions;
using RewriteWizard.Core;

namespace RewriteWizard.Tests;

/// <summary>Changing a formatted result in the preview.</summary>
public class EditTests
{
    private const string Page = "<p>Hello <b>big</b> world</p><ul><li>one</li><li>two <a href=\"https://a.example\">link</a></li><li>three</li></ul><p>Bye</p>";
    private const string PageText = "Hello big world\n• one\n• two link\n• three\nBye";

    private static Answer Read(string html, string text)
    {
        var data = Encoding.UTF8.GetBytes("Version:0.9\r\nStartHTML:-1\r\nEndHTML:-1\r\nStartFragment:00000085\r\nEndFragment:EEEEEEEE\r\n");
        var body = Encoding.UTF8.GetBytes(html);
        var header = $"Version:0.9\r\nStartHTML:-1\r\nEndHTML:-1\r\nStartFragment:{data.Length:D8}\r\nEndFragment:{data.Length + body.Length:D8}\r\n";
        Assert.Equal(data.Length, header.Length);
        var formatted = FormattedText.Read([.. Encoding.UTF8.GetBytes(header), .. body, 0], text)!;
        return formatted.Apply(formatted.Markup);
    }

    private static string Fragment(Answer answer) =>
        Regex.Match(Encoding.UTF8.GetString(answer.Html!), "<!--StartFragment-->(.*)<!--EndFragment-->", RegexOptions.Singleline).Groups[1].Value;

    [Theory]
    [InlineData("Hello big world", "Hello huge world", "<b>big</b>", "<b>huge</b>")]
    [InlineData("Hello big world", "Hello bigger world!", "<b>big</b> world", "<b>bigger</b> world!")]
    [InlineData("Hello big world", "Oh, hello big old world", "Hello <b>big</b> world", "Oh, hello <b>big</b> old world")]
    [InlineData("Hello big world", "Hello world", "Hello <b>big</b> world", "Hello  world")]
    [InlineData("• two link", "• 2 good link", "two <a", "2 good <a")]
    [InlineData("two link", "two linked words", ">link</a>", ">linked words</a>")]
    [InlineData("\n• one", "", "<li>one</li>", "")]
    [InlineData("\n• three", "", "<li>three</li>", "")]
    [InlineData("• one", "• one\nmore", "<li>one</li>", "<li>one<br>more</li>")]
    [InlineData("world", "world\nSecond line", "world</p>", "world<br>Second line</p>")]
    [InlineData("Bye", "Bye now", "Bye", "Bye now")]
    public void An_edit_keeps_the_formatting_around_it(string from, string to, string html, string changed)
    {
        var answer = Read(Page, PageText);
        Assert.Equal(PageText, answer.Text.ReplaceLineEndings("\n"));
        var edited = answer.Edit(PageText.Replace(from, to));
        Assert.NotNull(edited.Html);
        Assert.Equal(Page.Replace(html, changed).Replace("  ", " "), Fragment(edited).Replace("  ", " ").Replace("<b> </b>", ""));
    }

    [Fact]
    public void Edits_in_two_places_and_one_after_the_other_both_stay()
    {
        var once = Read(Page, PageText).Edit(PageText.Replace("big", "huge").Replace("three", "four"));
        var twice = once.Edit(once.Text.Replace("Bye", "See you"));
        Assert.Equal(Page.Replace("big", "huge").Replace("three", "four").Replace("Bye", "See you"), Fragment(twice));
    }

    [Theory]
    [InlineData("world\n• one", "world one")]
    [InlineData("Hello big world\n• one\n• two link\n• three\nBye", "Something else")]
    public void An_edit_that_breaks_the_structure_becomes_plain_text_exactly_as_typed(string from, string to)
    {
        var typed = PageText.Replace(from, to);
        var edited = Read(Page, PageText).Edit(typed);
        if (edited.Html is null) Assert.Null(edited.Looks);
        Assert.Equal(typed, edited.Text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Deleting_a_numbered_item_renumbers_the_rest()
    {
        var answer = Read("<ol><li>a</li><li>b</li><li>c</li></ol>", "1. a\r\n2. b\r\n3. c");
        Assert.Equal("<ol><li>a</li><li>c</li></ol>", Fragment(answer.Edit("1. a\n3. c")));
    }

    [Fact]
    public void Random_edits_never_paste_something_else_than_the_user_sees()
    {
        var random = new Random(7);
        var answer = Read(Page, PageText);
        var kept = 0;
        for (var i = 0; i < 3000; i++)
        {
            var text = PageText;
            for (var n = random.Next(1, 4); n > 0; n--)
            {
                var at = random.Next(text.Length + 1);
                text = text.Remove(at, Math.Min(random.Next(6), text.Length - at)).Insert(at, new[] { "", "x", " new ", "\n", "two", "<b>", "שלום" }[random.Next(7)]);
            }
            var edited = answer.Edit(text);
            string Lines(string s) => string.Join("\n", s.Trim().ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim(' ')));
            Assert.Equal(Lines(text), Lines(edited.Text));
            if (edited.Html is not null)
            {
                kept++;
                Assert.Equal(edited.Text.Trim().ReplaceLineEndings("\n"), string.Concat(edited.Looks!.Select(l => l.Text)));
                Assert.DoesNotContain('\uE000', Fragment(edited));
            }
        }
        Assert.True(kept > 1500, $"Only {kept} of 3000 edits kept the formatting.");
    }

    [Fact]
    public void The_preview_knows_how_each_piece_looks()
    {
        var looks = Read(Page, PageText).Looks!;
        Assert.Equal(PageText, string.Concat(looks.Select(l => l.Text)));
        Assert.Contains(new LookPart("big", TextLook.Bold), looks);
        Assert.Contains(new LookPart("link", TextLook.Link), looks);
        looks = Read("<b style=\"font-weight:normal\"><span style=\"font-weight:700;font-style:italic\">A</span><span style=\"font-weight:400;text-decoration:underline\">B</span></b>", "AB").Looks!;
        Assert.Equal([new("A", TextLook.Bold | TextLook.Italic), new("B", TextLook.Underline)], looks);
    }
}
