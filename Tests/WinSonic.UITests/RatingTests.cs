using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace WinSonic.UITests;

/// <summary>Rating with the stars on an album's page, in a song's menu and in its row.</summary>
[Trait("Category", "UI")]
public sealed class RatingTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    private const string AlbumId = "album-Test Artist-Test Album";

    [Fact]
    public void An_album_keeps_the_rating_it_was_given_on_its_page()
    {
        app.OpenPage("Albums");
        app.ClickText("Test Album");
        var stars = Retry.WhileNull(Stars, TimeSpan.FromSeconds(5)).Result!.BoundingRectangle;
        AssertHoverShowsWhatAClickDoes(stars, star => stars.Left + (int)(stars.Width * (star - 0.5) / 5));
        // A click in the middle of the stars is on the third.
        app.Click("RatingStars");
        Assert.True(Retry.WhileFalse(() => app.Server.Ratings.GetValueOrDefault(AlbumId) == 3, TimeSpan.FromSeconds(5)).Success,
            $"The server has {app.Server.Ratings.GetValueOrDefault(AlbumId)} stars.");

        app.OpenPage("Songs");
        app.Row("Test Song 0001");
        app.OpenPage("Albums");
        app.ClickText("Test Album");

        Assert.True(Retry.WhileFalse(() => Stars()?.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault?.Contains('3') == true,
            TimeSpan.FromSeconds(5)).Success, "The page doesn't show the rating.");
    }

    [Fact]
    public void A_song_can_be_rated_in_its_row_without_playing_it()
    {
        app.OpenPage("Songs");
        var row = app.Row("Test Song 0002").BoundingRectangle;
        var header = app.MainWindow.FindFirstDescendant(cf => cf.ByName("Sort by Rating")).BoundingRectangle;

        // Near the right end of the column, which is the fifth star.
        var star = new System.Drawing.Point(header.Left + (int)(header.Width * 0.82), row.Top + row.Height / 2);
        Mouse.MoveTo(star);
        Mouse.DoubleClick(star);

        AssertRating("song-0002", 5);
        Assert.Contains("Rated 5 of 5", app.Row("Test Song 0002").Name);
        Assert.Empty(app.Server.RequestsTo("stream"));
    }

    [Fact]
    public void Pointing_at_the_stars_in_a_row_shows_what_a_click_does()
    {
        app.OpenPage("Songs");
        var row = app.Row("Test Song 0008").BoundingRectangle;
        var header = app.MainWindow.FindFirstDescendant(cf => cf.ByName("Sort by Rating")).BoundingRectangle;
        var cell = new System.Drawing.Rectangle(header.Left, row.Top + 4, header.Width, row.Height - 8);
        // Stars of 20 after a margin of 6, in a column of 116.
        AssertHoverShowsWhatAClickDoes(cell, star => header.Left + (int)(header.Width * (6 + 20 * (star - 0.5)) / 116));
    }

    [Fact]
    public void A_song_can_be_rated_and_unrated_in_its_menu()
    {
        app.OpenPage("Songs");
        app.Row("Test Song 0004").RightClick();
        ClickMenuStars();
        AssertRating("song-0004", 3);

        app.Row("Test Song 0004").RightClick();
        ClickMenuStars();
        AssertRating("song-0004", 0);
    }

    [Fact]
    public void A_song_can_be_rated_with_the_keyboard()
    {
        app.OpenPage("Songs");
        app.Row("Test Song 0006").Click();
        Keyboard.TypeSimultaneously(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);
        Assert.True(Retry.WhileNull(() => app.FindInAnyWindow("Play Now"), TimeSpan.FromSeconds(5)).Success, "No menu.");
        Thread.Sleep(500);
        Keyboard.Press(VirtualKeyShort.DOWN); // From the main commands to the stars,
        Thread.Sleep(200);
        Keyboard.Press(VirtualKeyShort.RIGHT); // and one more star.
        AssertRating("song-0006", 1);
        Keyboard.Press(VirtualKeyShort.DOWN); // Moves on instead of taking the star back.
        Thread.Sleep(500);
        AssertRating("song-0006", 1);
        Keyboard.Press(VirtualKeyShort.ESCAPE);
    }

    // Rates with the fourth star and removes that rating again.
    private static void AssertHoverShowsWhatAClickDoes(System.Drawing.Rectangle area, Func<int, int> xOfStar)
    {
        int y = area.Top + area.Height / 2;
        int fiveStars = Hover(5);
        Assert.True(fiveStars > 0, "Pointing at the fifth star of something unrated fills no stars.");
        AssertFilled([1, 2, 3, 4, 5], "unrated");

        Hover(4);
        Mouse.Click(new System.Drawing.Point(xOfStar(4), y));
        Thread.Sleep(700);
        Assert.Equal(4, Filled(Colored())); // Not hollow yet, although the mouse is on the rating.
        Hover(5);
        AssertFilled([1, 2, 3, 0, 5], "rated 4");

        Hover(4);
        Mouse.Click(new System.Drawing.Point(xOfStar(4), y));
        Thread.Sleep(700);
        Assert.Equal(0, Filled(Colored())); // Not filled again yet, although the mouse is on an unrated star.
        Hover(5);
        AssertFilled([1, 2, 3, 4, 5], "unrated again");

        void AssertFilled(int[] expected, string state)
        {
            var actual = Enumerable.Range(1, 5).Select(star => Filled(Hover(star))).ToArray();
            Assert.True(expected.SequenceEqual(actual), $"While {state}, pointing at stars 1 to 5 fills {string.Join(", ", actual)}.");
        }

        int Filled(int colored) => (int)Math.Round(5.0 * colored / fiveStars);

        int Hover(int star)
        {
            WinSonicApp.PointAt(xOfStar(star), y);
            Thread.Sleep(300);
            return Colored();
        }

        // Only the filled stars have a color; everything else is gray.
        int Colored()
        {
            using var image = FlaUI.Core.Capturing.Capture.Rectangle(area);
            int count = 0;
            for (int x = 0; x < image.Bitmap.Width; x++)
            {
                for (int line = 0; line < image.Bitmap.Height; line++)
                {
                    var color = image.Bitmap.GetPixel(x, line);
                    count += Math.Max(color.R, Math.Max(color.G, color.B)) - Math.Min(color.R, Math.Min(color.G, color.B)) > 60 ? 1 : 0;
                }
            }
            return count;
        }
    }

    private void ClickMenuStars()
    {
        var stars = Retry.WhileNull(() => app.FindInAnyWindow("Rating"), TimeSpan.FromSeconds(5)).Result;
        Assert.True(stars != null, "The menu has no stars.");
        Thread.Sleep(500); // The menu is still opening.
        stars.Click();
    }

    private void AssertRating(string id, int stars) => Assert.True(
        Retry.WhileFalse(() => app.Server.Ratings.GetValueOrDefault(id) == stars, TimeSpan.FromSeconds(5)).Success,
        $"The server has {app.Server.Ratings.GetValueOrDefault(id)} stars instead of {stars}. Requests: "
        + string.Join(", ", app.Server.RequestsTo("setRating").Select(r => $"{r.Query["id"]}={r.Query["rating"]}")));

    private AutomationElement? Stars() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("RatingStars"));
}
