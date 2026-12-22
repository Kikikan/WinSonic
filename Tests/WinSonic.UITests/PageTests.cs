using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>
/// Opening every page with a library that has something to show on it. The albums page once failed
/// to load for an album the server described in an unexpected way.
/// </summary>
[Trait("Category", "UI")]
public sealed class PageTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    [Fact]
    public void Albums_page_opens_an_album_with_its_songs()
    {
        app.OpenPage("Albums");
        app.ClickText("Test Album");

        app.Row("Test Song 0001");
        AssertNoError();
    }

    [Fact]
    public void Artists_page_opens_an_artist_and_their_album()
    {
        app.OpenPage("Artists");
        app.ClickText("Test Artist");
        app.ClickText("Test Album");

        app.Row("Test Song 0001");
        AssertNoError();
    }

    [Fact]
    public void Genres_page_opens_a_genre_with_its_albums_and_songs()
    {
        app.OpenPage("Genres");
        app.GenreTile("Test Genre").Click();
        app.ClickText("Test Album");
        app.Row("Test Song 0001");

        app.Click("NavigationViewBackButton");
        app.Click("GenreSongsTab");

        app.Row("Test Song 0001");
        AssertNoError();
    }

    [Fact]
    public async Task A_genre_can_be_played_from_its_right_click_menu()
    {
        app.OpenPage("Genres");
        app.GenreTile("Test Genre").RightClick();
        app.MenuCommand("Play Now");

        Assert.True(await app.WaitUntilPlaying("song-0001"), "The genre did not start playing.");
        AssertNoError();
    }

    [Fact]
    public void Playlists_page_opens_a_playlist_with_its_songs()
    {
        app.OpenPage("Playlists");
        app.ClickText("Test Playlist");

        app.Row("Test Song 0001");
        AssertNoError();
    }

    [Fact]
    public void Search_opens_with_its_shortcut_in_a_narrow_window()
    {
        // The navigation pane, which has the search box, is closed there.
        using (app.Narrow())
        {
            app.OpenPage("Albums");
            app.Search("Test Song 0007");

            // The typed keys arrive one after the other.
            Retry.WhileFalse(() => app.SearchText() == "Test Song 0007", TimeSpan.FromSeconds(5));
            Assert.Equal("Test Song 0007", app.SearchText());
            AssertNoError();
        }
    }

    [Fact]
    public void Server_form_is_left_with_every_way_to_go_back()
    {
        app.Click("SettingsItem");
        Thread.Sleep(1000); // Clicks while the page is still sliding in are dropped.
        app.OpenPage("Servers");
        Action[] ways = [() => app.Click("NavigationViewBackButton"), app.PressAltLeft, app.ClickMouseBack];
        foreach (var goBack in ways)
        {
            app.Click("AddServerButton");
            Assert.True(Retry.WhileFalse(() => app.Exists("TestConnectionButton"), TimeSpan.FromSeconds(5)).Success, "The form did not open.");
            Assert.True(app.IsEnabled("NavigationViewBackButton"));

            goBack();

            Assert.True(Retry.WhileFalse(() => app.Exists("AddServerButton"), TimeSpan.FromSeconds(5)).Success, "The list did not come back.");
            Assert.False(app.IsEnabled("NavigationViewBackButton"));
        }
        AssertNoError();
    }

    [Fact]
    public void Logging_is_off_until_it_is_turned_on_in_the_settings()
    {
        OpenDiagnostics();
        Assert.False(app.IsOn("LoggingToggle"));

        app.Click("LoggingToggle");
        app.OpenPage("Songs");
        OpenDiagnostics();

        Assert.True(app.IsOn("LoggingToggle"));
        app.Click("LoggingToggle");
        AssertNoError();
    }

    private void OpenDiagnostics()
    {
        app.Click("SettingsItem");
        app.OpenPage("Diagnostics");
    }

    /// <summary>Unexpected errors show a dialog with this title (App.ShowError).</summary>
    private void AssertNoError() => Assert.Null(Retry.WhileNull(
        () => app.FindInAnyWindow("Something went wrong"), TimeSpan.FromSeconds(1)).Result);
}
