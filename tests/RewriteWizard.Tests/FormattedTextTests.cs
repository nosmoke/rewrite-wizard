using System.Text;
using System.Text.RegularExpressions;
using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class FormattedTextTests
{
    private static byte[] Clip(string fragment, string before = "<html><head><style>p.MsoNormal{font-family:Calibri}</style></head><body><!--StartFragment-->")
    {
        const string after = "<!--EndFragment--></body></html>";
        string Header(int a, int b, int c, int d) => $"Version:0.9\r\nStartHTML:{a:D8}\r\nEndHTML:{b:D8}\r\nStartFragment:{c:D8}\r\nEndFragment:{d:D8}\r\n";
        var size = Header(0, 0, 0, 0).Length;
        int start = size + Encoding.UTF8.GetByteCount(before), end = start + Encoding.UTF8.GetByteCount(fragment);
        return Encoding.UTF8.GetBytes(Header(size, end + after.Length, start, end) + before + fragment + after + "\0");
    }

    /// <summary>Cuts the fragment out by the byte positions in the header, as another app would.</summary>
    private static string Fragment(Answer answer)
    {
        var all = Encoding.UTF8.GetString(answer.Html!);
        int At(string name) => int.Parse(Regex.Match(all, name + @":(\d+)").Groups[1].Value);
        Assert.StartsWith("<html>", Encoding.UTF8.GetString(answer.Html!, At("StartHTML"), 6));
        Assert.Equal(answer.Html!.Length - 1, At("EndHTML"));
        return Encoding.UTF8.GetString(answer.Html!, At("StartFragment"), At("EndFragment") - At("StartFragment"));
    }

    [Fact]
    public void Bold_and_links_come_back_as_they_were()
    {
        const string html = "<p class=MsoNormal>See <b style='color:red'>teh</b> <a href=\"https://a.example/?x=1&amp;y=2\">page &amp; more</a></p>";
        var text = FormattedText.Read(Clip(html), "See teh page & more")!;
        Assert.Equal("<p_1>See <b_2>teh</b_2> <a_3>page & more</a_3></p_1>", text.Markup);
        Assert.DoesNotContain("example", text.Markup);
        var answer = text.Apply(text.Markup.Replace("teh", "the"));
        Assert.Equal(html.Replace("teh", "the"), Fragment(answer));
        Assert.Equal("See the page & more", answer.Text);
        Assert.Contains("p.MsoNormal{font-family:Calibri}", Encoding.UTF8.GetString(answer.Html!));
    }

    [Fact]
    public void Lists_keep_their_items()
    {
        const string html = "<p>To do:</p>\r\n<ul>\r\n<li>one</li>\r\n<li><b>two</b></li>\r\n</ul><ol><li>x</li><li>y</li></ol>";
        var text = FormattedText.Read(Clip(html), "To do:\r\none\r\ntwo\r\nx\r\ny")!;
        var answer = text.Apply(text.Markup);
        Assert.Equal("<p>To do:</p><ul><li>one</li><li><b>two</b></li></ol>".Replace("</ol>", "</ul>") + "<ol><li>x</li><li>y</li></ol>", Fragment(answer));
        Assert.Equal("To do:\r\n• one\r\n• two\r\n1. x\r\n2. y", answer.Text);
    }

    [Theory]
    [InlineData("<P>Some <B>bold</B> text</P>\r\n<UL>\r\n<LI>One\r\n<LI>Two</LI></UL>", "<p_1>Some <b_2>bold</b_2> text</p_1>\n<ul_3><li_4>One</li_4>\n<li_4>Two</li_4>\n</ul_3>")]
    [InlineData("<p>Some <b>bold</b> text<ul><li>One<ul><li>Two</ul><li>Three</ul>", "<p_1>Some <b_2>bold</b_2> text</p_1>\n<ul_3><li_4>One<ul_3><li_4>Two</li_4>\n</ul_3>\n</li_4>\n<li_4>Three</li_4>\n</ul_3>")]
    [InlineData("<p>Some <b>bold</b> text<ul><li>One</li></ul></p>", "<p_1>Some <b_2>bold</b_2> text</p_1>\n<ul_3><li_4>One</li_4>\n</ul_3>")]
    [InlineData("<table><tr><td>One<td>Two<tr><td>Three</table>", "<table_1><tr_2><td_3>One</td_3>\n<td_3>Two</td_3>\n</tr_2>\n<tr_2><td_3>Three</td_3>\n</tr_2>\n</table_1>")]
    public void Formatting_stays_when_the_html_leaves_out_end_tags(string html, string markup)
    {
        var text = FormattedText.Read(Clip(html), "One Two Three");
        Assert.Equal(markup, text?.Markup);
        Assert.NotNull(text!.Apply(text.Markup).Html);
    }

    [Fact]
    public void Word_bullets_stay_and_are_not_sent_as_text()
    {
        const string bullet = "<![if !supportLists]><span style='font-family:Symbol'>·<span>&nbsp;&nbsp;</span></span><![endif]>";
        var html = $"<p class=MsoListParagraph style='mso-list:l0 level1 lfo1'>{bullet}Buy\r\nmilk<o:p></o:p></p>";
        var text = FormattedText.Read(Clip(html), "·  Buy milk")!;
        Assert.Equal("<p_1><bullet_2/>Buy milk</p_1>", text.Markup);
        var answer = text.Apply("<p_1><bullet_2/>Buy oat milk</p_1>");
        Assert.Contains(bullet + "Buy oat milk</p>", Fragment(answer));
        Assert.Equal("• Buy oat milk", answer.Text);
    }

    [Theory]
    [InlineData("<p>just text</p>")]
    [InlineData("<b style=\"font-weight:normal;\" id=\"docs-internal-guid-1\"><p dir=\"ltr\"><span style=\"font-weight:400\">just text</span></p></b>")]
    [InlineData("<p><b>just</p></b> text")]
    public void Plain_or_broken_html_is_treated_as_plain_text(string html) => Assert.Null(FormattedText.Read(Clip(html), "just text"));

    [Theory]
    [InlineData("the text")]
    [InlineData("<b_1>the text")]
    [InlineData("<b_1>the text</i_2>")]
    [InlineData("<b_9>the text</b_9>")]
    public void A_damaged_answer_is_pasted_as_clean_plain_text(string reply)
    {
        var text = FormattedText.Read(Clip("<b>teh</b> <i>text</i>"), "teh text")!;
        Assert.Equal(new Answer("the text"), text.Apply(reply));
    }

    [Fact]
    public void Translating_into_Hebrew_turns_the_direction_around()
    {
        var text = FormattedText.Read(Clip("<p dir=\"ltr\" style=\"text-align: left; color: red\">Hello <b>world</b></p>"), "Hello world")!;
        var fragment = Fragment(text.Apply("<p_1>שלום <b_2>עולם</b_2></p_1>"));
        Assert.StartsWith("<p dir=\"rtl\" style=\"", fragment);
        Assert.DoesNotContain("text-align", fragment);
        Assert.Contains("color: red", fragment);
    }

    [Fact]
    public void Code_signs_in_the_text_are_not_mistaken_for_tags()
    {
        var text = FormattedText.Read(Clip("a &lt; b and &lt;script&gt; is <b>bad</b>"), " a < b and <script> is bad ")!;
        var answer = text.Apply(text.Markup);
        Assert.Equal(" a &lt; b and &lt;script&gt; is <b>bad</b> ", Fragment(answer));
        Assert.Equal(" a < b and <script> is bad ", answer.Text);
    }

    [Theory]
    [InlineData("<p_1>Hi <b_2>you</b_2> and <a_", "Hi you and ")]
    [InlineData("<p_1>Hi</", "Hi")]
    [InlineData("1 < 2", "1 < 2")]
    public void Tags_never_show_while_the_answer_arrives(string soFar, string shown) => Assert.Equal(shown, FormattedText.Strip(soFar));

    [Fact]
    public void Claude_is_told_about_the_tags_only_when_there_are_some()
    {
        var settings = new AppSettings();
        Assert.Contains("<b_1>", PromptBuilder.Build(settings, settings.Actions[0], "<b_1>x</b_1>", formatted: true).System);
        Assert.DoesNotContain("<b_1>", PromptBuilder.Build(settings, settings.Actions[0], "x").System);
    }
}
