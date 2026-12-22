using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.ViewModels;

namespace WinSonic.Model.Tests;

/// <summary>Bringing the play queue back after a restart, and continuing one from another device.</summary>
public sealed class QueueMemoryTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(5);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "WinSonicTests-" + Guid.NewGuid().ToString("N"));
    private readonly Server _server;

    public QueueMemoryTests()
    {
        _server = Connect(_fake);
    }

    public void Dispose()
    {
        _fake.Dispose();
        if (System.IO.Directory.Exists(_folder))
        {
            System.IO.Directory.Delete(_folder, recursive: true);
        }
    }

    private static Server Connect(FakeSubsonicServer fake) => new("Test", fake.Address, fake.Username, fake.Password);

    private static async Task<List<Song>> Songs(Server server, params int[] numbers)
    {
        var all = await SubsonicApiHelper.GetAllSongs(server);
        return [.. numbers.Select(n => all[n - 1])];
    }

    private async Task<PlayQueueState> Queue(int index, int seconds, params int[] numbers) =>
        new(await Songs(_server, numbers), index, TimeSpan.FromSeconds(seconds));

    /// <summary>A restarted app: nothing is left but the files and the settings.</summary>
    private async Task<(QueueMemory Memory, PlayQueueState? State)> Start(params Server[] servers)
    {
        var memory = new QueueMemory(_folder);
        Server[] all = servers.Length > 0 ? servers : [_server];
        return (memory, await memory.Load(all, all, TimeSpan.FromSeconds(10)));
    }

    private static void AssertQueue(PlayQueueState? state, int index, int seconds, params string[] ids)
    {
        Assert.NotNull(state);
        Assert.Equal(ids, state.Songs.Select(s => s.Id));
        Assert.Equal(index, state.CurrentIndex);
        Assert.Equal(seconds, state.Position.TotalSeconds, 0.01);
    }

    private void SaveOnPhone(int index, int seconds, DateTimeOffset changed, params string[] ids) =>
        _fake.PlayQueue = new(ids, index, seconds * 1000, changed);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_queue_comes_back_after_a_restart_even_with_the_same_song_twice(bool byIndex)
    {
        _fake.Extensions = byIndex ? new() { ["indexBasedQueue"] = [1], ["formPost"] = [1] } : null;
        var (memory, nothing) = await Start();
        Assert.Null(nothing);

        await memory.Save(await Queue(2, 61, 1, 2, 1), send: true);

        AssertQueue((await Start()).State, 2, 61, "song-0001", "song-0002", "song-0001");
        Assert.Equal(byIndex ? 2 : 0, _fake.PlayQueue!.Index);
        Assert.Equal(61000, _fake.PlayQueue.Position);
    }

    [Fact]
    public async Task The_queue_comes_back_when_the_server_is_down_and_does_not_replace_a_newer_one_there()
    {
        var (memory, _) = await Start();
        await memory.Save(await Queue(0, 30, 1, 2), send: true);
        SaveOnPhone(0, 5, DateTimeOffset.UtcNow, "song-0004");

        _fake.FailEndpoint("getPlayQueue");
        (memory, var state) = await Start();
        AssertQueue(state, 0, 30, "song-0001", "song-0002");
        Assert.Equal("Test Song 0001", state!.Songs[0].Title);
        Assert.Equal(180, state.Songs[0].Duration);
        Assert.Contains("id=song-0001", state.Songs[0].CoverImageUri.Query);

        await memory.Save(state, send: true); // Nothing was played yet.
        Assert.Equal(["song-0004"], _fake.PlayQueue!.SongIds);

        await memory.Save(state with { CurrentIndex = 1 }, send: true); // Now it was.
        Assert.Equal(["song-0001", "song-0002"], _fake.PlayQueue!.SongIds);
    }

    [Fact]
    public async Task A_queue_saved_by_another_device_is_continued_even_if_the_servers_clock_is_behind()
    {
        SaveOnPhone(1, 42, DateTimeOffset.UtcNow, "song-0003", "song-0004");
        var (memory, state) = await Start(); // The first start on this device.
        AssertQueue(state, 1, 42, "song-0003", "song-0004");

        await memory.Save(await Queue(0, 10, 1), send: true);
        SaveOnPhone(0, 99, DateTimeOffset.UtcNow.AddHours(-1), "song-0005");

        AssertQueue((await Start()).State, 0, 99, "song-0005");
    }

    [Fact]
    public async Task Changes_the_server_missed_are_kept_and_sent_later()
    {
        var (memory, _) = await Start();
        await memory.Save(await Queue(0, 10, 1), send: true);
        _fake.FailEndpoint("savePlayQueue");
        await memory.Save(await Queue(0, 20, 2, 3), send: true);
        Assert.Equal(["song-0001"], _fake.PlayQueue!.SongIds);

        (memory, var state) = await Start();
        AssertQueue(state, 0, 20, "song-0002", "song-0003");

        await memory.Save(state!, send: true);
        Assert.Equal(["song-0002", "song-0003"], _fake.PlayQueue!.SongIds);
    }

    [Fact]
    public async Task A_cleared_queue_stays_cleared()
    {
        var (memory, _) = await Start();
        await memory.Save(await Queue(0, 10, 1, 2), send: true);

        // Classic servers refuse to save an empty queue, and keep the old one.
        _fake.FailEndpoint("savePlayQueue");
        await memory.Save(PlayQueueState.Empty, send: true);
        Assert.NotNull(_fake.PlayQueue);
        (memory, var state) = await Start();
        Assert.Null(state);

        await memory.Save(PlayQueueState.Empty, send: true);
        Assert.Null(_fake.PlayQueue);
    }

    [Fact]
    public async Task Leaving_the_app_open_does_not_replace_what_another_device_saved()
    {
        var (memory, _) = await Start();
        var paused = await Queue(0, 10, 1, 2);
        await memory.Save(paused, send: true);
        SaveOnPhone(0, 50, DateTimeOffset.UtcNow, "song-0003");

        await memory.Save(paused, send: true); // On exit.

        Assert.Equal(["song-0003"], _fake.PlayQueue!.SongIds);
        AssertQueue((await Start()).State, 0, 50, "song-0003");
    }

    [Fact]
    public async Task A_queue_from_two_servers_stays_on_this_device_and_loses_only_a_removed_servers_songs()
    {
        using var otherFake = FakeSubsonicServer.WithSongs(5);
        var other = Connect(otherFake);
        var (memory, _) = await Start(_server, other);
        List<Song> songs = [.. await Songs(_server, 1), .. await Songs(other, 2, 3), .. await Songs(_server, 4)];
        await memory.Save(new(songs, 2, TimeSpan.FromSeconds(33)), send: true);

        Assert.Null(_fake.PlayQueue);
        Assert.Null(otherFake.PlayQueue);
        AssertQueue((await Start(_server, other)).State, 2, 33, "song-0001", "song-0002", "song-0003", "song-0004");
        // Its current song is gone, so the next one starts from the beginning.
        AssertQueue((await Start(_server)).State, 1, 0, "song-0001", "song-0004");
    }

    [Fact]
    public async Task A_damaged_file_does_not_keep_the_app_from_starting()
    {
        var (memory, _) = await Start();
        await memory.Save(await Queue(0, 10, 1), send: false);
        File.WriteAllText(Path.Combine(_folder, "queue.json"), "{ \"Id\":");

        Assert.Null((await Start()).State);
    }
}
