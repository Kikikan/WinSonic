using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinSonic.Model;
using WinSonic.Model.Api;

namespace WinSonic.ViewModels;

/// <summary>
/// Remembers the play queue: in files on this device, which works with any server, and on the server the songs are
/// from, so another device can continue it. A server only knows its own songs, so a queue with songs of several
/// servers stays on this device.
/// </summary>
/// <param name="folder">Where the files are kept.</param>
public sealed class QueueMemory(string folder)
{
    // Servers may round the position.
    private static readonly TimeSpan SamePosition = TimeSpan.FromSeconds(1);

    private readonly string _songsFile = Path.Combine(folder, "queue.json");
    // The place in the queue changes all the time and the songs rarely, so a long list isn't written each time.
    private readonly string _placeFile = Path.Combine(folder, "queue-place.json");

    private readonly object _lock = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly SemaphoreSlim _sending = new(1, 1);
    private PlayQueueState _state = PlayQueueState.Empty;
    private Place _place = new();
    // The songs that are in the file.
    private string? _writtenSongs;
    // The server's queue couldn't be read, and may be newer: leave it alone until the user changes this one.
    private bool _holdSending;

    /// <summary>
    /// The queue to continue with: the one last used on this device, or one that another device saved on a server
    /// since. Null if there is none.
    /// </summary>
    /// <param name="servers">Every server the user has set up. Songs of other servers are left out.</param>
    /// <param name="activeServers">The ones to ask for their queue.</param>
    /// <param name="timeout">How long to wait for the servers.</param>
    public async Task<PlayQueueState?> Load(IReadOnlyList<Server> servers, IReadOnlyList<Server> activeServers, TimeSpan timeout)
    {
        var (state, place) = await Task.Run(() => Read(servers)).ConfigureAwait(false);
        var answers = await Task.WhenAll(activeServers.Select(s => Ask(s, timeout))).ConfigureAwait(false);

        var newest = answers
            .Where(a => a.Queue != null && !place.WasSent(a.Server, a.Queue.State)
                // Clocks can differ, so where this device's queue was the last one sent, any other queue is a newer one.
                && (a.Queue.Changed > place.SavedAt || (place.SentIsLatest && (place.SentTo == null || place.SentTo == a.Server.CredentialKey))))
            .MaxBy(a => a.Queue!.Changed);
        if (newest?.Queue is ServerPlayQueue other)
        {
            state = other.State;
            place = new Place { SongsId = NewId(), SavedAt = DateTimeOffset.UtcNow, SentIsLatest = true }.Sent(newest.Server, state);
        }
        else if (state.Songs.Count > 0 && answers.FirstOrDefault(a => a.Server.CredentialKey == OnlyServer(state)?.CredentialKey)?.Queue?.State is { } same
            && SameSongs(same, state))
        {
            // Up to date, such as which songs are favourites.
            state = state with { Songs = same.Songs };
        }

        lock (_lock)
        {
            _state = state;
            _place = place;
            _holdSending = OnlyServer(state) is Server server
                && !answers.Any(a => a.Answered && a.Server.CredentialKey == server.CredentialKey);
        }
        await Write().ConfigureAwait(false);
        return state.Songs.Count > 0 ? state : null;
    }

    /// <summary>
    /// Saves the queue on this device if it changed, and then, if <paramref name="send"/> is set, on its server unless
    /// that has it already. Best effort: a failure is logged, and sending is tried again next time.
    /// </summary>
    public async Task Save(PlayQueueState state, bool send)
    {
        lock (_lock)
        {
            bool sameSongs = SameSongs(state, _state);
            if (!sameSongs || state.CurrentIndex != _state.CurrentIndex || !IsSamePosition(state.Position, _state.Position))
            {
                _state = state;
                _place = _place with
                {
                    SongsId = sameSongs ? _place.SongsId : NewId(),
                    SavedAt = DateTimeOffset.UtcNow,
                    SentIsLatest = false,
                };
                _holdSending = false;
            }
        }
        await Write().ConfigureAwait(false);
        if (send)
        {
            await Send().ConfigureAwait(false);
        }
    }

    private async Task Send()
    {
        await _sending.WaitAsync().ConfigureAwait(false);
        try
        {
            PlayQueueState state;
            Server? server;
            lock (_lock)
            {
                if (_place.SentIsLatest || _holdSending)
                {
                    return;
                }
                state = _state;
                server = state.Songs.Count > 0 ? OnlyServer(state) : _lastServer;
            }
            if (server == null)
            {
                return;
            }
            await SubsonicApiHelper.SavePlayQueue(server, state).ConfigureAwait(false);
            lock (_lock)
            {
                // It may have changed while it was sent.
                _place = (_place with { SentIsLatest = ReferenceEquals(state, _state) }).Sent(server, state);
                _lastServer = server;
            }
            await Write().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ApiLog.Write?.Invoke($"The queue was not saved on the server: {ex.Message}");
        }
        finally
        {
            _sending.Release();
        }
    }

    // The server that has this device's queue, to empty it there too when the queue is cleared.
    private Server? _lastServer;

    private sealed record Answer(Server Server, bool Answered, ServerPlayQueue? Queue);

    private static async Task<Answer> Ask(Server server, TimeSpan timeout)
    {
        try
        {
            return new(server, true, await SubsonicApiHelper.GetPlayQueue(server).WaitAsync(timeout).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            ApiLog.Write?.Invoke($"The server's queue could not be read: {ex.Message}");
            return new(server, false, null);
        }
    }

    private (PlayQueueState, Place) Read(IReadOnlyList<Server> servers)
    {
        try
        {
            if (!File.Exists(_songsFile) || !File.Exists(_placeFile))
            {
                return (PlayQueueState.Empty, new());
            }
            var place = JsonSerializer.Deserialize<Place>(File.ReadAllText(_placeFile)) ?? new();
            var list = JsonSerializer.Deserialize<SongList>(File.ReadAllText(_songsFile)) ?? new("", []);
            _lastServer = servers.FirstOrDefault(s => s.CredentialKey == place.SentTo);
            // The app ended between writing the two files: the songs are the newer ones.
            bool samePlace = list.Id == place.SongsId;
            int index = samePlace ? place.Index : 0;
            var position = samePlace ? TimeSpan.FromMilliseconds(Math.Max(0, place.PositionMs)) : TimeSpan.Zero;

            List<Song> songs = [];
            int current = -1;
            for (int i = 0; i < list.Songs.Count; i++)
            {
                var server = servers.FirstOrDefault(s => s.CredentialKey == list.Songs[i].Server);
                if (i == index)
                {
                    current = songs.Count; // The next song that is left, if the server of this one was removed.
                    position = server == null ? TimeSpan.Zero : position;
                }
                if (server != null)
                {
                    songs.Add(list.Songs[i].ToSong(server));
                }
            }
            if (songs.Count == 0)
            {
                return (PlayQueueState.Empty, place);
            }
            _writtenSongs = songs.Count == list.Songs.Count && samePlace ? list.Id : null;
            return (new(songs, Math.Clamp(current, 0, songs.Count - 1), position), place with { SongsId = list.Id });
        }
        catch (Exception ex)
        {
            ApiLog.Write?.Invoke($"The saved queue could not be read: {ex.Message}");
            return (PlayQueueState.Empty, new());
        }
    }

    private async Task Write()
    {
        await _writing.WaitAsync().ConfigureAwait(false);
        try
        {
            PlayQueueState state;
            Place place;
            lock (_lock)
            {
                state = _state;
                place = _place with { Index = _state.CurrentIndex, PositionMs = (long)_state.Position.TotalMilliseconds };
            }
            await Task.Run(() =>
            {
                System.IO.Directory.CreateDirectory(folder);
                if (_writtenSongs != place.SongsId)
                {
                    WriteFile(_songsFile, new SongList(place.SongsId, [.. state.Songs.Select(SavedSong.From)]));
                    _writtenSongs = place.SongsId;
                }
                WriteFile(_placeFile, place);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ApiLog.Write?.Invoke($"The queue could not be saved: {ex.Message}");
        }
        finally
        {
            _writing.Release();
        }
    }

    // In one step, so the app ending meanwhile doesn't leave half a file.
    private static void WriteFile<T>(string path, T content)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(content));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static bool IsSamePosition(TimeSpan a, TimeSpan b) => (a - b).Duration() < SamePosition;

    private static bool SameSongs(PlayQueueState a, PlayQueueState b) => ReferenceEquals(a.Songs, b.Songs)
        || (a.Songs.Count == b.Songs.Count
            && a.Songs.Zip(b.Songs).All(p => p.First.Id == p.Second.Id && p.First.Server.CredentialKey == p.Second.Server.CredentialKey));

    /// <summary>The server all the songs are from, or null if there are several or no songs.</summary>
    private static Server? OnlyServer(PlayQueueState state)
    {
        var server = state.Songs.FirstOrDefault()?.Server;
        return server != null && state.Songs.All(s => s.Server.CredentialKey == server.CredentialKey) ? server : null;
    }

    /// <summary>The place in the queue, and what was last sent to a server.</summary>
    private sealed record Place
    {
        /// <summary>The <see cref="SongList"/> this belongs to.</summary>
        public string SongsId { get; init; } = "";
        public int Index { get; init; } = -1;
        public long PositionMs { get; init; }
        /// <summary>When the queue or the place in it last changed on this device.</summary>
        public DateTimeOffset SavedAt { get; init; }
        /// <summary>Nothing changed since the queue was sent (or there never was a queue).</summary>
        public bool SentIsLatest { get; init; } = true;
        /// <summary>The credential key of the server that was sent a queue last, and what that queue was.</summary>
        public string? SentTo { get; init; }
        public string? SentSongs { get; init; }
        public string? SentCurrent { get; init; }
        public long SentPositionMs { get; init; }

        public Place Sent(Server server, PlayQueueState state) => this with
        {
            SentTo = server.CredentialKey,
            SentSongs = Hash(state),
            SentCurrent = state.Current?.Id,
            SentPositionMs = (long)state.Position.TotalMilliseconds,
        };

        /// <summary>Whether a server's queue is the one this device sent it, so no other device saved one since.</summary>
        public bool WasSent(Server server, PlayQueueState state) => SentTo == server.CredentialKey
            && SentCurrent == state.Current?.Id
            && IsSamePosition(TimeSpan.FromMilliseconds(SentPositionMs), state.Position)
            && SentSongs == Hash(state);

        private static string Hash(PlayQueueState state) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', state.Songs.Select(s => s.Id)))));
    }

    private sealed record SongList(string Id, List<SavedSong> Songs);

    /// <summary>What it takes to show and play a song without asking its server. Contains no login.</summary>
    private sealed record SavedSong(string Server, string Id, string Title, string Album, string Artist, string? ArtistId,
        string MainArtist, string? CoverArt, string? ContentType, int Disc, int Track, bool Favourite, int Duration, int BitRate)
    {
        public static SavedSong From(Song song) => new(song.Server.CredentialKey, song.Id, song.Title, song.Album, song.Artist,
            song.ArtistId, song.MainArtist, song.CoverArtId, song.ContentType, song.DiskNumber, song.Track, song.IsFavourite,
            song.Duration, song.BitRate);

        public Song ToSong(Server server) => new(new Child
        {
            Id = Id,
            Title = Title,
            Album = Album,
            Artist = Artist,
            ArtistId = ArtistId,
            Artists = ArtistId == null ? null : [new ArtistID3 { Id = ArtistId, Name = MainArtist }],
            CoverArt = CoverArt,
            ContentType = ContentType,
            DiscNumber = Disc,
            Track = Track,
            Starred = Favourite ? DateTimeOffset.UnixEpoch : null,
            Duration = Duration,
            BitRate = BitRate,
        }, server);
    }
}
