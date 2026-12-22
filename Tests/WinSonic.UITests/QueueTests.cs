using FlaUI.Core.Tools;

namespace WinSonic.UITests;

/// <summary>
/// The queue keeps the playing song and the listed songs in step. Before PlayerService, two lists were mirrored
/// by index, and changing the queue while a song played could leave them pointing at different songs.
/// </summary>
[Trait("Category", "UI")]
public sealed class QueueTests(WinSonicApp app) : IClassFixture<WinSonicApp>
{
    /// <summary>Plays the first song and queues the others after it, from the songs page.</summary>
    private async Task PlayAndQueue(string first, params string[] queued)
    {
        app.OpenPage("Songs");
        app.Row(first).DoubleClick();
        Assert.True(await app.WaitUntilPlaying(SongId(first)), $"'{first}' did not start playing.");
        foreach (var title in queued)
        {
            app.RowCommand(title, "Add to Queue");
        }
    }

    private static string SongId(string title) => "song-" + title[^4..];

    [Fact]
    public async Task Removing_the_playing_song_from_the_queue_plays_the_next_one()
    {
        await PlayAndQueue("Test Song 0010", "Test Song 0011", "Test Song 0012");
        app.OpenQueue();

        app.RowCommand("Test Song 0010", "Remove");

        Assert.True(await app.WaitUntilPlaying("song-0011"), "The next song did not start playing.");
        Assert.Equal(["Test Song 0011", "Test Song 0012"], app.QueueTitles());
    }

    [Fact]
    public async Task Play_next_puts_the_song_right_after_the_playing_one()
    {
        await PlayAndQueue("Test Song 0020", "Test Song 0021", "Test Song 0022");

        app.RowCommand("Test Song 0025", "Play Next");
        app.OpenQueue();

        Assert.Equal(["Test Song 0020", "Test Song 0025", "Test Song 0021", "Test Song 0022"], app.QueueTitles());
    }

    [Fact]
    public async Task Next_in_the_player_bar_plays_the_next_song_in_the_queue()
    {
        await PlayAndQueue("Test Song 0005", "Test Song 0006");

        app.Click("NextButton");

        Assert.True(await app.WaitUntilPlaying("song-0006"), "The next song did not start playing.");
    }

    [Fact]
    public async Task Clearing_the_queue_can_be_undone()
    {
        // One click on Clear used to lose a queue built song by song.
        await PlayAndQueue("Test Song 0015", "Test Song 0016", "Test Song 0017");
        app.OpenQueue();

        app.Click("ClearButton");
        Assert.True(Retry.WhileTrue(() => app.QueueTitles().Count > 0, TimeSpan.FromSeconds(5)).Success, "The queue was not cleared.");
        var undo = Retry.WhileNull(() => app.FindInAnyWindow("Undo"), TimeSpan.FromSeconds(5)).Result;
        Assert.True(undo != null, "No Undo after clearing.");
        undo.Click();

        Assert.Equal(["Test Song 0015", "Test Song 0016", "Test Song 0017"],
            Retry.WhileEmpty(app.QueueTitles, TimeSpan.FromSeconds(5)).Result);
        Assert.Equal("Test Song 0015", app.PlayingInQueue());
        Assert.True(Retry.WhileFalse(() => app.NameOf("PlayPauseButton") == "Pause", TimeSpan.FromSeconds(5)).Success,
            "Playback did not resume.");
    }

    [Fact]
    public async Task The_queue_is_back_after_a_restart_paused_where_it_was()
    {
        await PlayAndQueue("Test Song 0018", "Test Song 0019");
        app.OpenQueue();
        app.Row("Test Song 0019").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0019"), "The picked song did not start playing.");
        Assert.True(Retry.WhileFalse(() => app.Server.PlayQueue is { Index: 1, SongIds.Length: 2 }, TimeSpan.FromSeconds(10)).Success,
            "The queue was not saved on the server.");
        app.Server.PlayQueue = app.Server.PlayQueue! with { Position = 100_000 }; // Of 180 seconds: it already counted as played.

        app.Restart();

        Assert.True(Retry.WhileFalse(() => app.NameOf("NowPlayingTitle") == "Test Song 0019", TimeSpan.FromSeconds(20)).Success,
            "The song is not back.");
        await Task.Delay(3000);
        Assert.Equal("Play", app.NameOf("PlayPauseButton"));
        Assert.Equal("1:40", app.NameOf("ElapsedText"));
        Assert.DoesNotContain(app.Server.Requests, r => r.Endpoint == "scrobble");
        app.OpenQueue();
        Assert.Equal(["Test Song 0018", "Test Song 0019"], app.QueueTitles());

        app.Click("PlayPauseButton");

        Assert.True(await app.WaitUntilPlaying("song-0019"), "The song did not continue.");
        Assert.DoesNotContain(app.Server.Requests, r => r.Endpoint == "scrobble" && r.Query["submission"] == "true");
    }

    [Fact]
    public async Task Lyrics_follow_the_song_and_clicking_a_line_plays_from_there()
    {
        app.Server.Lyrics["song-0007"] = """
            [{"lang":"xxx","synced":true,"line":[{"start":0,"value":"First line"},{"start":50000,"value":"Second line"},{"start":100000,"value":"Third line"}]}]
            """;
        await PlayAndQueue("Test Song 0007", "Test Song 0008");
        app.OpenQueue();
        app.OpenPage("Lyrics");
        AssertCurrentLine("First line");

        app.ClickText("Second line");
        AssertCurrentLine("Second line");

        app.Click("NextButton");
        Assert.True(Retry.WhileNull(() => app.FindInAnyWindow("This song has no lyrics on the server."), TimeSpan.FromSeconds(10)).Success,
            "The next song still shows lyrics.");

        void AssertCurrentLine(string line) => Assert.True(
            Retry.WhileNull(() => app.FindInAnyWindow($"{line}, Current line"), TimeSpan.FromSeconds(10)).Success, $"'{line}' is not highlighted.");
    }

    [Fact]
    public async Task Shuffling_the_queue_keeps_the_playing_song_playing()
    {
        // Rearranging the queue (shuffle, or dragging songs) must move the other songs around the one Windows is
        // playing; removing and re-adding it would skip to another song.
        await PlayAndQueue("Test Song 0021", "Test Song 0022", "Test Song 0023", "Test Song 0024", "Test Song 0025");
        app.OpenQueue();
        app.Row("Test Song 0023").DoubleClick();
        Assert.True(await app.WaitUntilPlaying("song-0023"), "The picked song did not start playing.");
        int nowPlayingNotices = app.Server.Requests.Count(r => r.Endpoint == "scrobble" && r.Query["submission"] == "false");

        app.Click("ShuffleButton");
        await Task.Delay(1000);

        var titles = app.QueueTitles();
        Assert.Equal(["Test Song 0021", "Test Song 0022", "Test Song 0023"], titles.Take(3));
        Assert.Equal(["Test Song 0024", "Test Song 0025"], titles.Skip(3).Order());
        Assert.Equal("Test Song 0023", app.PlayingInQueue());
        Assert.Equal(nowPlayingNotices, app.Server.Requests.Count(r => r.Endpoint == "scrobble" && r.Query["submission"] == "false"));
    }

    [Fact]
    public async Task Playing_a_related_song_keeps_the_queue()
    {
        await PlayAndQueue("Test Song 0001", "Test Song 0002", "Test Song 0003");
        app.OpenQueue();
        app.OpenPage("Related");

        app.Row("Test Song 0012").DoubleClick();

        Assert.True(await app.WaitUntilPlaying("song-0012"), "The related song did not start playing.");
        // The page follows the song that is playing now.
        Assert.True(await app.Server.WaitForRequest(r => r.Endpoint == "getSimilarSongs" && r.Query["id"] == "song-0012",
            TimeSpan.FromSeconds(10)) != null, "Songs similar to the new one were not asked for.");
        app.OpenPage("Queue");
        Assert.Equal(["Test Song 0001", "Test Song 0012", "Test Song 0002", "Test Song 0003"],
            Retry.WhileEmpty(app.QueueTitles, TimeSpan.FromSeconds(5)).Result);
    }

    [Fact]
    public async Task A_song_whose_stream_fails_still_plays()
    {
        // A dropped stream (or a server choking on many seeks) used to stop the song for good: Play did nothing
        // and only adding the song again helped.
        app.Server.FailStream("song-0028");
        app.OpenPage("Songs");

        app.Row("Test Song 0028").DoubleClick();

        Assert.True(Retry.WhileFalse(() => app.Server.Requests.Count(r => r.Endpoint == "stream" && r.Query["id"] == "song-0028") >= 2,
            TimeSpan.FromSeconds(30)).Success, "The failed stream was not tried again.");
        Assert.True(Retry.WhileFalse(() => app.NameOf("PlayPauseButton") == "Pause", TimeSpan.FromSeconds(10)).Success,
            "The song is not playing.");
    }
}
