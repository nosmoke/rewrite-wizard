using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class IconPlaceTests
{
    private static readonly Box Large = new(100, 100, 900, 500);

    [Theory]
    [InlineData(870, 480)]
    [InlineData(120, 110)]
    [InlineData(950, 300)] // Beside the box.
    [InlineData(500, 60)] // Above it.
    public void The_icon_stays_where_it_was_dropped(double x, double y)
    {
        foreach (var scale in new[] { 1, 1.5 }) Assert.Equal((x, y), IconPlace.From(Large, x, y, scale).At(Large, scale));
    }

    [Fact]
    public void It_keeps_its_corner_in_another_box_and_on_another_screen()
    {
        var place = IconPlace.From(Large, 130, 480, 1);
        Assert.Equal(new(true, false, 30, -20), place);
        Assert.Equal((30, 180), place.At(new(0, 0, 300, 200), 1));
        Assert.Equal((60, 160), place.At(new(0, 0, 300, 200), 2));
    }

    [Fact]
    public void It_does_not_leave_a_small_box_on_the_other_side()
    {
        Assert.Equal((0, 0), IconPlace.From(Large, 700, 350, 1).At(new(0, 0, 120, 30), 1));
        Assert.Equal((120, 30), IconPlace.From(Large, 300, 250, 1).At(new(0, 0, 120, 30), 1));
    }

    [Fact]
    public void The_place_is_saved_for_each_app()
    {
        var store = new SettingsStore(Directory.CreateTempSubdirectory().FullName);
        var settings = store.Load();
        Assert.Empty(settings.IconPlaces);
        settings.IconPlaces["chrome"] = new(true, false, 30, -20);
        store.Save(settings);
        Assert.Equal(new(true, false, 30, -20), store.Load().IconPlaces["chrome"]);
        File.WriteAllText(store.FilePath, """{"IconPlaces":{"chrome":null}}""");
        Assert.Empty(store.Load().IconPlaces);
        File.WriteAllText(store.FilePath, """{"IconPlaces":null}""");
        Assert.Empty(store.Load().IconPlaces);
    }
}
