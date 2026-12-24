using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;
using WinSonic.ViewModels;

namespace WinSonic.Model.Tests;

/// <summary>Songs kept on the device: downloads, and the rolling cache of played songs.</summary>
public sealed class SongStoreTests : IDisposable
{
    // Every song of the fake server is a WAV file of this size.
    private const long SongSize = 960_044;

    private readonly FakeSubsonicServer _fake = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "WinSonicTests-" + Guid.NewGuid().ToString("N"));
    private readonly Server _server;
    private readonly List<Server> _servers;
    private SongStore _store;

    public SongStoreTests()
    {
        for (int i = 1; i <= 5; i++)
        {
            _fake.Songs.Add(new FakeSong($"song-{i}", $"Song {i}", BitRate: 900));
        }
        _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);
        _servers = [_server];
        _store = Open();
    }

    public void Dispose()
    {
        _store.CancelDownloads();
        _store.Flush().Wait();
        _fake.Dispose();
        if (System.IO.Directory.Exists(_folder))
        {
            System.IO.Directory.Delete(_folder, recursive: true);
        }
    }

    private SongStore Open() => new(_folder, () => _servers) { CacheLimit = 10 * SongSize };

    private async Task Restart()
    {
        await _store.Flush();
        _store = Open();
    }

    private async Task<List<Song>> Songs() => await SubsonicApiHelper.GetAllSongs(_server);

    private async Task Settled(SongStore? store = null)
    {
        store ??= _store;
        for (int i = 0; i < 200 && store.Status.Waiting > 0; i++)
        {
            await Task.Delay(50);
        }
        Assert.Equal(0, store.Status.Waiting);
    }

    private string[] SongFiles() =>
        [.. System.IO.Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is not (".json" or ".tmp"))];

    [Fact]
    public async Task Downloaded_playlist_can_be_played_after_a_restart_without_the_server()
    {
        var songs = await Songs();
        var playlist = new SongCollection("playlist-1", "Mine", IsPlaylist: true);
        List<Song> order = [songs[2], songs[0], songs[2]]; // A playlist can have a song twice.
        _store.Download(order, playlist);
        await Settled();
        await Restart();
        _fake.Requests.Clear();

        var (server, collection) = Assert.Single(_store.GetCollections());
        var downloaded = _store.GetDownloads(server, collection);

        Assert.Equal(playlist, collection);
        Assert.Equal(["song-3", "song-1", "song-3"], downloaded.Select(s => s.Id));
        Assert.All(downloaded, s => Assert.Equal(SongSize, new FileInfo(_store.Find(s)!.Path).Length));
        Assert.Empty(_fake.Requests);
    }

    [Fact]
    public async Task Downloaded_song_shows_a_rating_given_later_even_after_a_restart()
    {
        _store.Download([(await Songs())[0]]);
        await Settled();
        EventHandler<RatingChange> apply = (_, change) => _store.Apply(change);
        Ratings.Changed += apply;

        await Ratings.Set((await Songs())[0], 4); // Another copy, as on another page.
        Ratings.Changed -= apply;

        Assert.Equal(4, Assert.Single(_store.GetDownloads()).Rating);
        await Restart();
        Assert.Equal(4, Assert.Single(_store.GetDownloads()).Rating);
    }

    [Fact]
    public async Task Server_converts_downloads_to_the_download_quality_whatever_the_streaming_quality_is()
    {
        _fake.Extensions = new() { ["transcoding"] = [1] };
        _server.DownloadMaxBitRate = 128;
        var song = (await Songs())[0];

        _store.Download([song]);
        await Settled();

        Assert.Contains("128000", Assert.Single(_fake.RequestsTo("getTranscodeDecision")).Body);
        Assert.Equal("0", Assert.Single(_fake.RequestsTo("getTranscodeStream")).Query["offset"]);
        Assert.Empty(_fake.RequestsTo("download"));
        // The streaming quality is the original, but a download is what the user wants to hear.
        Assert.Equal("opus", _store.Find(song)?.Codec);
    }

    [Fact]
    public async Task Classic_server_converts_downloads_through_stream()
    {
        _server.DownloadMaxBitRate = 192;
        _store.Download([(await Songs())[0]]);
        await Settled();

        var request = Assert.Single(_fake.RequestsTo("stream"));
        Assert.Equal(("mp3", "192"), (request.Query["format"], request.Query["maxBitRate"]));
    }

    [Fact]
    public async Task Downloading_again_replaces_only_songs_of_another_quality()
    {
        var songs = await Songs();
        _store.Download([songs[0]]);
        await Settled();
        _store.Download([songs[0]]);
        await Settled();
        Assert.Single(_fake.RequestsTo("download"));

        _server.DownloadMaxBitRate = 128;
        _store.Download([songs[0]]);
        await Settled();

        Assert.Equal("mp3", _store.Find(songs[0])?.Codec);
        Assert.Single(SongFiles());
    }

    [Fact]
    public async Task Refused_download_is_reported_and_leaves_no_file()
    {
        _fake.DownloadsForbidden = true; // An error with HTTP 200, which must not be taken for a song.
        int reported = 0;
        _store.DownloadsFailed += (_, _) => reported++;
        _store.Download((await Songs())[..2]);
        await Settled();

        Assert.Equal(2, _store.Status.Failed);
        Assert.Contains("not authorized", _store.Status.Error!.Message);
        Assert.Empty(_store.GetDownloads());
        Assert.Empty(SongFiles());
        await Task.Delay(100);
        Assert.Equal(1, reported);
    }

    [Fact]
    public async Task Connection_lost_halfway_stops_the_downloads_until_they_are_retried()
    {
        var songs = await Songs();
        _fake.CutStreams = true;
        _store.Download(songs);
        await Settled();

        Assert.Equal(5, _store.Status.Failed);
        Assert.Empty(SongFiles());
        Assert.Equal(2, _fake.RequestsTo("download").Count()); // One song, tried twice; not all five.

        _fake.CutStreams = false;
        await Task.Delay(100);
        _store.ResumeDownloads(retryFailed: true);
        await Settled();
        Assert.Equal(5, _store.GetDownloads().Count);
    }

    [Fact]
    public async Task Downloads_continue_after_a_restart()
    {
        var songs = await Songs();
        _fake.CutStreams = true;
        _store.Download(songs);
        await Settled();
        _fake.CutStreams = false;

        await Restart();
        _store.ResumeDownloads();
        await Settled();

        Assert.Equal(songs.Select(s => s.Id), _store.GetDownloads().Select(s => s.Id));
    }

    [Fact]
    public async Task Cache_drops_what_was_not_played_for_the_longest_time_but_never_downloads()
    {
        var songs = await Songs();
        _store.Download([songs[4]]);
        await Settled();
        _store.CacheLimit = 2 * SongSize;
        await _store.Cache(songs[0]);
        await _store.Cache(songs[1]);
        _store.SetPlaying(songs[0]); // Played again, so the second one is older now.
        _store.SetPlaying(null);

        await _store.Cache(songs[2]);

        Assert.Equal([true, false, true, false, true], songs.Select(s => _store.Find(s) != null));
        Assert.Equal(2 * SongSize, _store.CacheSize);
        Assert.Equal(3, SongFiles().Length);

        await Restart(); // The limit is applied at the start as well.
        _store.CacheLimit = 0;
        Assert.Equal([false, false, false, false, true], songs.Select(s => _store.Find(s) != null));
        Assert.Single(SongFiles());
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(2.5, 1)] // Whole songs go.
    [InlineData(1, 2)]
    [InlineData(0, 2)] // All but the playing one.
    public async Task Smaller_cache_removes_what_was_announced(double limitInSongs, int removed)
    {
        var songs = await Songs();
        foreach (var song in songs[..3])
        {
            await _store.Cache(song);
        }
        _store.SetPlaying(songs[0]);
        long limit = (long)(limitInSongs * SongSize);

        long announced = _store.GetSizeOver(limit);
        Assert.Equal(3 * SongSize, _store.CacheSize); // Asking changes nothing.
        _store.CacheLimit = limit;

        Assert.Equal(removed * SongSize, announced);
        Assert.Equal((3 - removed) * SongSize, _store.CacheSize);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(256, 0.5)]
    [InlineData(1024, 2)]
    [InlineData(7680, 4.5)] // Between the sizes to choose from.
    [InlineData(20480, 6)]
    public void Cache_sizes_have_their_place_on_the_slider(int megabytes, double position)
    {
        Assert.Equal(position, CacheScale.ToPosition(megabytes), 6);
        Assert.Equal(megabytes, CacheScale.ToMegabytes(position));
    }

    [Theory]
    [InlineData(270.1, 241.5, 2.63, 22.17)] // About 11% stays.
    [InlineData(270.1, 0, 24.8, 0)]
    [InlineData(81.5, 81.5, 0, 7.48)]
    [InlineData(5, 4, 2, 4)] // Too little to see otherwise.
    [InlineData(0, 0, 0, 0)]
    public void Cache_bar_shows_how_much_stays_and_how_much_goes(double usedMb, double removedMb, double kept, double removed)
    {
        var bar = CacheScale.GetBar((long)(usedMb * 1024 * 1024), (long)(removedMb * 1024 * 1024), stepLength: 47);

        Assert.Equal(kept, bar.Kept, 0.02);
        Assert.Equal(removed, bar.Removed, 0.02);
    }

    [Fact]
    public async Task Playing_song_stays_when_the_cache_is_turned_off()
    {
        var songs = await Songs();
        await _store.Cache(songs[0]);
        _store.SetPlaying(songs[0]);
        _store.CacheLimit = 0;
        Assert.NotNull(_store.Find(songs[0]));

        _store.SetPlaying(songs[1]);

        Assert.Null(_store.Find(songs[0]));
        Assert.Empty(SongFiles());
    }

    [Fact]
    public async Task Song_larger_than_the_cache_is_not_cached()
    {
        var songs = await Songs();
        await _store.Cache(songs[0]);
        _store.CacheLimit = SongSize - 1;

        await _store.Cache(songs[1]);

        Assert.Equal(0, _store.CacheSize);
        Assert.Empty(SongFiles());
    }

    [Fact]
    public async Task Cached_song_of_a_lower_quality_is_only_used_when_the_server_is_away()
    {
        _server.MaxBitRate = 128;
        var song = (await Songs())[0];
        await _store.Cache(song);
        Assert.NotNull(_store.Find(song));

        _server.MaxBitRate = 0;

        Assert.Null(_store.Find(song));
        Assert.NotNull(_store.Find(song, anyQuality: true));
        await _store.Cache(song);
        Assert.Null(_store.Find(song)!.Codec); // The original has taken its place.
        Assert.Single(SongFiles());
    }

    [Fact]
    public async Task Downloading_a_cached_song_keeps_its_file()
    {
        var song = (await Songs())[0];
        await _store.Cache(song);

        _store.Download([song]);
        await Settled();
        _store.CacheLimit = 0;

        Assert.True(_store.IsDownloaded(song));
        Assert.NotNull(_store.Find(song));
        Assert.Empty(_fake.RequestsTo("download"));
    }

    [Fact]
    public async Task Files_are_in_their_folder_under_a_readable_name()
    {
        _fake.Songs.Clear();
        _fake.Songs.AddRange([new("a", "What? 100% #1/2...", Artist: "AC/DC"), new("b", "What? 100% #1/2...", Artist: "AC/DC"),
            new("c", new string('x', 300))]);
        var songs = await Songs();

        _store.Download(songs[..2]);
        await Settled();
        await _store.Cache(songs[2]);

        Assert.Equal(Path.Combine(_store.DownloadFolder, "AC_DC - What_ 100% #1_2.wav"), _store.Find(songs[0])!.Path);
        Assert.Equal(Path.Combine(_store.DownloadFolder, "AC_DC - What_ 100% #1_2 (2).wav"), _store.Find(songs[1])!.Path);
        Assert.StartsWith(Path.Combine(_store.CacheFolder, "Test Artist - xxx"), _store.Find(songs[2])!.Path);
    }

    [Fact]
    public async Task Downloading_a_cached_song_moves_its_file_once_it_is_not_playing()
    {
        var songs = await Songs();
        await _store.Cache(songs[0]);
        _store.SetPlaying(songs[0]);
        _store.Download([songs[0]]);
        Assert.StartsWith(_store.CacheFolder, _store.Find(songs[0])!.Path);
        Assert.Equal(0, _store.CacheSize); // It counts as a download at once.
        List<string> changed = [];
        _store.FilesChanged += (_, keys) => changed.AddRange(keys);

        _store.SetPlaying(null);

        Assert.StartsWith(_store.DownloadFolder, _store.Find(songs[0])!.Path);
        Assert.Equal([SongStore.Key(songs[0])], changed); // So the player uses the new place.
        Assert.Single(SongFiles());
    }

    [Fact]
    public async Task Songs_from_before_there_were_two_folders_are_kept()
    {
        var song = (await Songs())[0];
        _store.Download([song]);
        await Settled();
        await _store.Flush();
        string index = Path.Combine(_folder, "songs.json");
        File.Move(_store.Find(song)!.Path, Path.Combine(_folder, "0123abcd.wav"));
        File.WriteAllText(index, File.ReadAllText(index).Replace(@"Downloads\\Test Artist - Song 1.wav", "0123abcd.wav"));

        await Restart();

        Assert.Equal(Path.Combine(_store.DownloadFolder, "Test Artist - Song 1.wav"), _store.Find(song)?.Path);
        Assert.Single(SongFiles());
    }

    [Fact]
    public async Task Files_the_user_puts_in_the_folders_are_left_alone()
    {
        var song = (await Songs())[0];
        _store.Download([song]);
        await Settled();
        string own = Path.Combine(_store.DownloadFolder, "My own.wav");
        File.WriteAllText(own, "mine");

        await Restart();
        _store.Remove([song]);
        await Restart();

        Assert.Equal([own], SongFiles());
    }

    [Fact]
    public async Task Removing_an_album_keeps_songs_that_a_downloaded_playlist_needs()
    {
        var songs = await Songs();
        var album = new SongCollection("a", "Album", IsPlaylist: false);
        _store.Download(songs[..3], album);
        _store.Download(songs[2..4], new("p", "Playlist", IsPlaylist: true));
        await Settled();

        _store.Remove(_server, album);

        Assert.Equal(["song-3", "song-4"], _store.GetDownloads().Select(s => s.Id));
        Assert.Equal("Playlist", Assert.Single(_store.GetCollections()).Collection.Name);
        Assert.Equal(2, SongFiles().Length);
    }

    [Fact]
    public async Task File_in_use_is_deleted_later()
    {
        var song = (await Songs())[0];
        _store.Download([song]);
        await Settled();
        using (File.OpenRead(_store.Find(song)!.Path)) // As the player does.
        {
            _store.Remove([song]);
            Assert.False(_store.IsDownloaded(song));
            Assert.Single(SongFiles());
        }

        await Restart();

        Assert.Empty(SongFiles());
    }

    [Fact]
    public async Task Downloads_are_listed_in_the_order_they_were_added()
    {
        var songs = await Songs();
        await _store.Cache(songs[4]);
        _store.Download(songs[..3]);
        await Settled();
        _store.Remove(songs[..3]);

        _store.Download(songs);
        await Settled();

        Assert.Equal(songs.Select(s => s.Id).Where(id => id != "song-5").Prepend("song-5"), _store.GetDownloads().Select(s => s.Id));
    }

    [Fact]
    public async Task Opus_file_that_does_not_play_is_downloaded_again_as_mp3()
    {
        _fake.Extensions = new() { ["transcoding"] = [1] };
        _server.DownloadMaxBitRate = 128;
        var song = (await Songs())[0];
        _store.Download([song]);
        await Settled();

        _store.AllowOpus = false;
        _store.Reject(song);
        await Settled();

        Assert.Equal("mp3", _store.Find(song)?.Codec);
    }

    [Fact]
    public async Task Downloads_follow_an_edited_server_and_go_with_a_removed_one()
    {
        var songs = await Songs();
        _store.Download(songs[..2], new("a", "Album", IsPlaylist: false));
        await Settled();
        var settings = new ServerSettingGroup();
        settings.AddServer(_server);
        settings.ServerReplaced += (from, to) => _store.MoveServer(from.CredentialKey, to.CredentialKey);
        _server.DownloadMaxBitRate = 192;
        var moved = new Server("Moved", "http://localhost:1/new", _server.Username, _server);

        settings.ReplaceServer(_server, moved);
        _servers[0] = moved;

        Assert.Equal(192, moved.DownloadMaxBitRate);
        var (server, album) = Assert.Single(_store.GetCollections());
        Assert.All(_store.GetDownloads(server, album), s => Assert.NotNull(_store.Find(s)));
        Assert.Equal(2, _store.GetDownloads(server, album).Count);

        _store.RemoveServer(moved.CredentialKey);
        Assert.Empty(SongFiles());
    }
}
