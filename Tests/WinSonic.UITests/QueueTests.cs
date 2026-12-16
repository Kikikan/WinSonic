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
}
