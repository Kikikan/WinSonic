using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>
/// The home page, and its player card, which takes the place of the player bar there. There must always be one player:
/// with none the music can't be stopped, and with two it is unclear which one counts.
/// </summary>
[Trait("Category", "UI")]
public sealed class HomeTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    private async Task PlaySong(string title)
    {
        app.OpenPage("Songs");
        app.Row(title).DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-" + title[^4..]), $"'{title}' did not start playing.");
    }

    private void AssertOnHome() =>
        Assert.True(Retry.WhileFalse(() => app.Exists("PlayerCardHeading"), TimeSpan.FromSeconds(10)).Success, "The home page is not open.");

    /// <summary>One player is visible, and it is the card on the home page and the bar elsewhere.</summary>
    private void AssertOnePlayer(bool onHome)
    {
        Assert.True(Retry.WhileFalse(() => app.Exists("PlayerCardHeading") == onHome && app.Count("PlayPauseButton") == 1,
            TimeSpan.FromSeconds(5)).Success,
            $"{app.Count("PlayPauseButton")} players; the card is {(app.Exists("PlayerCardHeading") ? "visible" : "hidden")}.");
    }

    [Fact]
    public async Task The_song_goes_on_when_leaving_home_and_coming_back()
    {
        await PlaySong("Test Song 0003");
        app.SeekTo(60);

        app.OpenPage("Home");
        AssertOnePlayer(onHome: true);
        Assert.Equal("Test Song 0003", app.NameOf("NowPlayingTitle"));
        app.AssertElapsedBetween(60, 80);

        app.OpenPage("Albums");
        AssertOnePlayer(onHome: false);
        Assert.Equal("Test Song 0003", app.NameOf("NowPlayingTitle"));
        Assert.Equal("Pause", app.NameOf("PlayPauseButton"));
        app.AssertElapsedBetween(60, 90);
    }

    [Fact]
    public async Task Switching_pages_faster_than_the_player_moves_leaves_one_player()
    {
        await PlaySong("Test Song 0004");
        var home = app.MainWindow.FindFirstDescendant(cf => cf.ByName("Home"))!;
        var albums = app.MainWindow.FindFirstDescendant(cf => cf.ByName("Albums"))!;

        for (int i = 0; i < 5; i++)
        {
            home.Click();
            Thread.Sleep(60);
            albums.Click();
            Thread.Sleep(60);
        }
        AssertOnePlayer(onHome: false);

        home.Click();
        AssertOnePlayer(onHome: true);
    }

    [Fact]
    public async Task Without_a_queue_there_is_no_bar_until_a_song_plays()
    {
        app.Server.PlayQueue = null;
        app.Restart();
        AssertOnHome();

        app.OpenPage("Albums");
        Thread.Sleep(1000);
        Assert.False(app.Exists("PlayPauseButton"));

        await PlaySong("Test Song 0005");
        AssertOnePlayer(onHome: false);
    }

    [Fact]
    public void A_list_opens_in_full_and_back_returns_home()
    {
        app.OpenPage("Home");
        app.Click("SeeAllMostPlayedButton");
        Assert.True(Retry.WhileFalse(() => app.NameOf("AlbumListTitle") == "Most played", TimeSpan.FromSeconds(5)).Success, "The list did not open.");
        app.ClickText("Test Album");
        app.Row("Test Song 0001");

        app.Click("NavigationViewBackButton");
        Assert.True(Retry.WhileFalse(() => app.Exists("AlbumListTitle"), TimeSpan.FromSeconds(5)).Success, "The list did not come back.");
        app.Click("NavigationViewBackButton");

        AssertOnHome();
    }

    [Fact]
    public async Task An_album_opened_while_music_plays_shows_its_name()
    {
        // The player's way from the card to the bar once made the page show itself before it knew its album.
        await PlaySong("Test Song 0006");
        app.OpenPage("Home");
        AssertOnePlayer(onHome: true);

        app.ClickText("Test Album");

        app.Row("Test Song 0001");
        Assert.False(app.Exists("PlayerCardHeading"));
        Assert.True(app.FindInAnyWindow("Test Album") != null, "The album's name is missing.");
    }

    [Fact]
    public void An_album_goes_back_to_where_it_was_opened()
    {
        app.OpenPage("Home");
        app.ClickText("Test Album");
        app.Row("Test Song 0001");
        app.Click("NavigationViewBackButton");
        AssertOnHome();

        // Faster than the album moves.
        app.ClickText("Test Album");
        app.Click("NavigationViewBackButton");
        AssertOnHome();
        Assert.True(app.FindInAnyWindow("Test Album") != null, "The album is gone from the home page.");
    }

    [Fact]
    public void A_list_has_its_albums_every_time_it_is_opened()
    {
        // The second time it once stayed empty: the page took the last visit's scrolling height for its own. That takes
        // more albums than fit on the page.
        for (int i = 1; i <= 40; i++)
        {
            app.Server.Songs.Add(new($"extra-{i}", $"Extra {i}", Album: $"Extra Album {i}"));
        }
        app.OpenPage("Home");
        for (int visit = 1; visit <= 4; visit++)
        {
            app.Click("SeeAllMostPlayedButton");
            // The home page only has the first five.
            Assert.True(Retry.WhileNull(() => app.FindInAnyWindow("Extra Album 20"), TimeSpan.FromSeconds(10)).Success,
                $"The list is not complete on visit {visit}.");
            app.Click("NavigationViewBackButton");
            AssertOnHome();
        }
    }

    [Fact]
    public async Task A_decade_plays_only_its_own_songs()
    {
        app.Server.Songs[6] = app.Server.Songs[6] with { Year = 1990 };
        app.Server.Songs[7] = app.Server.Songs[7] with { Year = 1999 };
        app.Server.Songs[8] = app.Server.Songs[8] with { Year = 2003 };
        app.OpenPage("Home");
        app.Click("RefreshButton");
        Assert.True(await app.Server.WaitForRequest(r => r.Endpoint == "getRandomSongs", TimeSpan.FromSeconds(10)) != null,
            "The decades were not asked for.");
        Thread.Sleep(1000); // Until the answers are in.

        app.Click("DecadeMixButton");
        app.MenuCommand("1990s");

        Assert.True(Retry.WhileFalse(() => app.NameOf("QueuePlaceText") == "Song 1 of 2", TimeSpan.FromSeconds(10)).Success,
            $"The card says '{app.NameOf("QueuePlaceText")}'.");
        app.OpenQueue();
        Assert.Equal(["Test Song 0007", "Test Song 0008"], app.QueueTitles().Order());
    }
}
