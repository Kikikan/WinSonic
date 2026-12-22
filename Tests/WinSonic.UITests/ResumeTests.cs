using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>
/// Continuing a streamed FLAC song part-way through. If it is sought while paused, Windows reads the whole file up to
/// there, which can take minutes, and says all the while that it is done. So only listening shows whether the song plays.
/// </summary>
[Trait("Category", "UI")]
public sealed class ResumeTests : IClassFixture<WinSonicApp>
{
    private const double Tone = 0.01;

    private readonly WinSonicApp app;

    public ResumeTests(WinSonicApp app)
    {
        this.app = app;
        app.Server.Songs[0] = app.Server.Songs[0] with { Tone = Tone, Flac = true };
    }

    [Theory]
    [InlineData(5)]
    [InlineData(110)]
    public void A_song_continues_after_a_restart(int position)
    {
        Restart(position);
        app.AssertElapsedBetween(position, position);

        app.Click("PlayPauseButton");

        AssertPlays();
        app.AssertElapsedBetween(position + 1, position + 9);
        Assert.Equal("Mute", app.NameOf("MuteButton"));
    }

    [Fact]
    public void Seeking_before_continuing_after_a_restart_plays_from_the_new_place()
    {
        Restart(20);
        app.SeekTo(100);
        app.AssertElapsedBetween(100, 100);

        app.Click("PlayPauseButton");

        AssertPlays();
        app.AssertElapsedBetween(101, 115);
    }

    /// <summary>Starts the app again, like after closing it at a position in the song.</summary>
    private void Restart(int position)
    {
        app.Server.PlayQueue = new(["song-0001"], 0, position * 1000, DateTimeOffset.UtcNow);
        app.Restart();
        Assert.True(Retry.WhileFalse(() => app.NameOf("NowPlayingTitle") == "Test Song 0001", TimeSpan.FromSeconds(20)).Success,
            "The song is not back.");
        Thread.Sleep(2000); // Until Windows has opened it.
    }

    private void AssertPlays() => Assert.True(Retry.WhileFalse(
        () => Math.Abs(AudioMeter.GetPeak(app.App.ProcessId) - Tone) < Tone * 0.15,
        TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(50)).Success, "The song can't be heard soon.");
}
