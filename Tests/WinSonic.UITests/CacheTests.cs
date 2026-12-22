using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>
/// Playing cached songs from this device, without streaming them again. Apart from <see cref="DownloadTests"/>, which
/// downloads every song: those aren't cached.
/// </summary>
[Trait("Category", "UI")]
public sealed class CacheTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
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
