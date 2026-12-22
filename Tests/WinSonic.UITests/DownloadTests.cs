using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>Playing downloaded songs from this device, without the server's help.</summary>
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
}
