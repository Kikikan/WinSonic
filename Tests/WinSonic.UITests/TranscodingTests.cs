using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>
/// With a quality limit the server converts songs while sending them, so they can't be sought: the app has to ask
/// for a new stream from the chosen place, without that looking like a new song.
/// </summary>
[Trait("Category", "UI")]
public sealed class TranscodingTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    [Fact]
    public async Task Seeking_a_converted_song_continues_from_there()
    {
        ChooseQuality("Low");
        app.OpenPage("Songs");
        app.Row("Test Song 0003").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0003"), "The song did not start playing.");
        app.RowCommand("Test Song 0004", "Add to Queue");
        Assert.True(await Converted("song-0003", offset: "0"), "The song was not asked for converted.");

        SeekTo(60);
        Assert.True(await Converted("song-0003", offset: "60"), "The server was not asked to continue from 1:00.");
        AssertElapsedBetween(61, 75);
        Assert.Equal("Pause", app.NameOf("PlayPauseButton"));

        // Seeking while paused stays paused.
        app.Click("PlayPauseButton");
        SeekTo(30);
        Assert.True(await Converted("song-0003", offset: "30"), "The server was not asked to continue from 0:30.");
        await Task.Delay(2000);
        Assert.Equal("Play", app.NameOf("PlayPauseButton"));
        AssertElapsedBetween(30, 30);

        app.Click("PlayPauseButton");
        AssertElapsedBetween(32, 45);
        // The seeks didn't count as playing the song again.
        Assert.Single(app.Server.Requests, r => r.Endpoint == "scrobble" && r.Query["id"] == "song-0003" && r.Query["submission"] == "false");

        app.Click("NextButton");
        Assert.True(await app.WaitUntilPlaying("song-0004"), "The next song did not start playing.");
        AssertElapsedBetween(0, 10);
        // Going back plays the song from its start, not from where the last seek began its stream.
        int fromStart = Requests("getTranscodeStream", "song-0003", offset: "0");
        app.Click("PreviousButton");
        Assert.True(Retry.WhileFalse(() => Requests("getTranscodeStream", "song-0003", offset: "0") > fromStart,
            TimeSpan.FromSeconds(15)).Success, "The song was not asked for from its start again.");
        AssertElapsedBetween(0, 10);
    }

    [Fact]
    public async Task Seeking_an_original_file_does_not_ask_for_a_new_stream()
    {
        app.OpenPage("Songs");
        app.Row("Test Song 0012").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0012"), "The song did not start playing.");

        SeekTo(60);

        AssertElapsedBetween(61, 75);
        Assert.DoesNotContain(app.Server.Requests, r => r.Endpoint is "getTranscodeDecision" or "getTranscodeStream"
            && r.Query["mediaId"] == "song-0012");
    }

    [Fact]
    public async Task Choosing_a_quality_applies_to_songs_already_queued()
    {
        app.OpenPage("Songs");
        app.Row("Test Song 0020").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0020"), "The song did not start playing.");
        app.RowCommand("Test Song 0021", "Add to Queue");

        ChooseQuality("Low");
        app.Click("NextButton");

        Assert.True(await Converted("song-0021", offset: "0"), "The queued song was not asked for converted.");
    }

    private int Requests(string endpoint, string songId, string offset) => app.Server.Requests.Count(r =>
        r.Endpoint == endpoint && r.Query["mediaId"] == songId && r.Query["offset"] == offset);

    private void ChooseQuality(string quality)
    {
        app.MainWindow.SetForeground();
        app.Click("SettingsItem");
        Thread.Sleep(1000); // Clicks while the page is still sliding in are dropped.
        app.OpenPage("Playback");
        var box = Retry.WhileNull(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("Quality of UI test server")),
            TimeSpan.FromSeconds(5)).Result;
        Assert.True(box != null, "No quality choice for the server.");
        Thread.Sleep(700); // Clicks on a page that is still sliding in are dropped.
        box.Click();
        var item = Retry.WhileNull(() => app.FindInAnyWindow(quality), TimeSpan.FromSeconds(5)).Result;
        Assert.True(item != null, $"No '{quality}' to choose.");
        item.Click();
        Thread.Sleep(500);
    }

    private void SeekTo(double seconds)
    {
        var slider = app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("SeekSlider"))!;
        var range = slider.Patterns.RangeValue.Pattern;
        // The bar gets the song's length a moment after it starts.
        Assert.True(Retry.WhileFalse(() => slider.IsEnabled && range.Maximum.Value >= seconds, TimeSpan.FromSeconds(10)).Success,
            $"The seek bar isn't ready: enabled {slider.IsEnabled}, length {range.Maximum.Value}.");
        range.SetValue(seconds);
    }

    private async Task<bool> Converted(string songId, string offset) => await app.Server.WaitForRequest(
        r => r.Endpoint == "getTranscodeStream" && r.Query["mediaId"] == songId && r.Query["offset"] == offset,
        TimeSpan.FromSeconds(15)) != null;

    private void AssertElapsedBetween(int from, int to)
    {
        int Elapsed()
        {
            var parts = app.NameOf("ElapsedText").Split(':');
            return parts.Length == 2 ? int.Parse(parts[0]) * 60 + int.Parse(parts[1]) : -1;
        }
        Assert.True(Retry.WhileFalse(() => Elapsed() >= from && Elapsed() <= to, TimeSpan.FromSeconds(20)).Success,
            $"The player shows {app.NameOf("ElapsedText")}, not {from}-{to} seconds.");
    }
}
