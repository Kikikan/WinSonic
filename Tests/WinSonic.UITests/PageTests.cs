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
    public void Playlists_page_opens_a_playlist_with_its_songs()
    {
        app.OpenPage("Playlists");
        app.ClickText("Test Playlist");

        app.Row("Test Song 0001");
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
