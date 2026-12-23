using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class LastChangeTests
{
    [Theory]
    [InlineData("Nothing wrong here.\r\n", "Nothing wrong here.", 0)]
    [InlineData("I has two dog", "I have two dogs", 2)]
    [InlineData("Hello how are you", "Hello, how are you?", 2)]
    public void Changed_places_are_counted(string before, string after, int expected) => Assert.Equal(expected, TextDiff.Count(before, after));

    [Fact]
    public void A_text_that_became_a_different_one_has_no_count() => Assert.Null(TextDiff.Count("Good morning everyone", "בוקר טוב לכולם"));
}
