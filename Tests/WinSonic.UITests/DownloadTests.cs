using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>Playing songs from this device: downloaded ones without the server's help, and cached ones without streaming again.</summary>
[Trait("Category", "UI")]
public sealed class DownloadTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    [Fact]
    public async Task Downloaded_playlist_plays_and_seeks_without_a_stream()
    {
        app.OpenPage("Playlists");
        app.ClickText("Test Playlist");
        app.Row("Test Song 0001");
        app.Click("DownloadButton");
        Assert.NotNull(await app.Server.WaitForRequest(r => r.Endpoint == "download" && r.Query["id"] == "song-0030", TimeSpan.FromSeconds(30)));

        app.OpenPage("Downloads");
        Assert.True(Retry.WhileFalse(() => app.NameOf("StatusText").StartsWith("30 songs"), TimeSpan.FromSeconds(10)).Success,
            $"The page says '{app.NameOf("StatusText")}'.");
        app.Server.MissingEndpoints.UnionWith(["stream", "download", "getTranscodeDecision", "getTranscodeStream"]);
        try
        {
            app.Row("Test Song 0003").DoubleClick();
            Assert.True(await app.WaitUntilPlaying("song-0003"), "The song did not start playing.");
            app.AssertElapsedBetween(2, 15);
            app.SeekTo(60);
            app.AssertElapsedBetween(61, 75);
            Assert.DoesNotContain(app.Server.Requests, r => r.Endpoint == "stream");
        }
        finally
        {
            app.Server.MissingEndpoints.Clear();
        }
    }

    [Fact]
    public async Task Cached_song_is_not_streamed_again()
    {
        SetCacheSize(2); // 1 GB.
        app.OpenPage("Songs");
        app.Row("Test Song 0010").DoubleClick();
        // Only the cache asks for errors in JSON; the player's own requests don't.
        Assert.NotNull(await app.Server.WaitForRequest(
            r => r.Endpoint == "stream" && r.Query["id"] == "song-0010" && r.Query["f"] == "json", TimeSpan.FromSeconds(20)));
        await Task.Delay(1000);
        int Streams() => app.Server.Requests.Count(r => r.Endpoint == "stream" && r.Query["id"] == "song-0010");
        int before = Streams();

        app.Row("Test Song 0011").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0011"), "The other song did not start playing.");
        app.Row("Test Song 0010").DoubleClick();

        Assert.True(Retry.WhileFalse(() => app.NameOf("NowPlayingTitle") == "Test Song 0010", TimeSpan.FromSeconds(10)).Success);
        app.AssertElapsedBetween(2, 15);
        Assert.Equal(before, Streams());
        SetCacheSize(0);
    }

    private void SetCacheSize(int position)
    {
        app.Click("SettingsItem");
        Thread.Sleep(1000); // Clicks while the page is still sliding in are dropped.
        app.OpenPage("Playback");
        var slider = Retry.WhileNull(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CacheSizeSlider")),
            TimeSpan.FromSeconds(5)).Result;
        Assert.True(slider != null, "No slider for the cache size.");
        slider.Patterns.RangeValue.Pattern.SetValue(position);
        Thread.Sleep(1000); // It is applied once the slider rests.
    }
}
