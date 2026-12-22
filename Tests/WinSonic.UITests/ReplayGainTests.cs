using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>
/// Windows loads the part that changes the loudness by itself, and plays on without it if it can't: only listening to
/// what the app plays shows that it works. These tests play a quiet tone.
/// </summary>
[Trait("Category", "UI")]
public sealed class ReplayGainTests : IClassFixture<WinSonicApp>
{
    private const double Tone = 0.01;

    private readonly WinSonicApp app;

    public ReplayGainTests(WinSonicApp app)
    {
        this.app = app;
        // Before any test opens the Songs page, which keeps what it loaded.
        SetSong(0, 12);
        SetSong(1, -12);
        SetSong(2, 0);
        SetSong(3, -12, Tone * 4);
        SetSong(4, 12);
        app.Server.Songs[4] = app.Server.Songs[4] with { Flac = true };
    }

    [Fact]
    public async Task Quiet_songs_are_boosted_and_loud_ones_turned_down()
    {
        app.OpenPage("Songs");
        app.Row("Test Song 0001").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0001"), "The song did not start playing.");
        app.RowCommand("Test Song 0002", "Add to Queue");
        AssertLevel(Tone, "Without ReplayGain");

        app.ChoosePlaybackSetting("ReplayGain mode", "Track");
        AssertLevel(Tone * 4, "The boosted song");
        Assert.Equal("Pause", app.NameOf("PlayPauseButton"));

        app.Click("NextButton");
        Assert.True(await app.WaitUntilPlaying("song-0002"), "The next song did not start playing.");
        AssertLevel(Tone / 4, "The song that is turned down");

        app.ChoosePlaybackSetting("ReplayGain mode", "Off");
        AssertLevel(Tone, "Turned off again");
    }

    [Fact]
    public async Task The_settings_say_when_the_playing_song_has_no_values()
    {
        app.OpenPage("Songs");
        app.Row("Test Song 0006").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0006"), "The song did not start playing.");
        app.RowCommand("Test Song 0001", "Add to Queue");

        app.ChoosePlaybackSetting("ReplayGain mode", "Track");
        Assert.True(Retry.WhileFalse(HasNote, TimeSpan.FromSeconds(5)).Success, "There is no note.");

        app.Click("NextButton");
        Assert.True(Retry.WhileTrue(HasNote, TimeSpan.FromSeconds(5)).Success, "The note stays for a song with values.");

        bool HasNote() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("No ReplayGain values")) != null;
    }

    /// <summary>
    /// That reopens the song and seeks to where it was, which Windows can't do with a streamed FLAC file that is
    /// playing already: it then stopped for good.
    /// </summary>
    [Fact]
    public async Task Turning_it_on_during_a_FLAC_song_continues_the_song()
    {
        app.Restart(); // Windows gets the effect the first time ReplayGain is turned on.
        app.OpenPage("Songs");
        app.Row("Test Song 0005").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0005"), "The song did not start playing.");
        app.SeekTo(60);
        app.AssertElapsedBetween(61, 75);

        app.ChoosePlaybackSetting("ReplayGain mode", "Track");

        AssertLevel(Tone * 4, "The song that continues");
        app.AssertElapsedBetween(62, 90);
        Assert.Equal("Pause", app.NameOf("PlayPauseButton"));

        app.Click("PlayPauseButton");
        AssertLevel(0, "The paused song");
        app.Click("PlayPauseButton");
        AssertLevel(Tone * 4, "The song that was paused");
    }

    /// <summary>The app gets a song's audio long before it is heard, so changing the level when it starts is too late.</summary>
    [Fact]
    public async Task A_loud_song_that_follows_without_a_gap_is_turned_down_from_its_start()
    {
        app.ChoosePlaybackSetting("ReplayGain mode", "Track");
        app.OpenPage("Songs");
        app.Row("Test Song 0003").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0003"), "The song did not start playing.");
        app.RowCommand("Test Song 0004", "Add to Queue");
        app.SeekTo(116); // It ends at 2:00.
        AssertLevel(Tone, "The first song");

        double loudest = 0;
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < end)
        {
            loudest = Math.Max(loudest, AudioMeter.GetPeak(app.App.ProcessId));
            await Task.Delay(5);
        }

        Assert.True(await app.WaitUntilPlaying("song-0004"), "The next song did not start playing.");
        AssertLevel(Tone, "The next song");
        Assert.InRange(loudest, Tone * 0.85, Tone * 1.15);
    }

    private void SetSong(int index, double gain, double tone = Tone) =>
        app.Server.Songs[index] = app.Server.Songs[index] with { Tone = tone, TrackGain = gain };

    private void AssertLevel(double expected, string what)
    {
        double level = 0;
        Assert.True(Retry.WhileFalse(() => Math.Abs((level = AudioMeter.GetPeak(app.App.ProcessId)) - expected) <= Math.Max(expected * 0.15, 0.0005),
            TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(50)).Success, $"{what} plays at {level:f4} instead of {expected:f4}.");
    }
}
