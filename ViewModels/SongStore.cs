using System.Collections.Immutable;
using System.Text.Json;
using WinSonic.Model;
using WinSonic.Model.Api;
using Directory = System.IO.Directory;

namespace WinSonic.ViewModels;

/// <summary>An album or playlist that was downloaded as a whole, so its songs can be listed without the server.</summary>
/// <param name="Id">The album's or playlist's id on the server.</param>
public sealed record SongCollection(string Id, string Name, bool IsPlaylist);

/// <summary>A song's file on this device.</summary>
/// <param name="Codec">The format the server converted it to, such as opus or mp3; null for the original file.</param>
public sealed record SongFile(string Path, string? Codec);

/// <summary>What the downloads are doing.</summary>
/// <param name="Current">The song being downloaded, if any.</param>
/// <param name="Waiting">Songs still to download, including <paramref name="Current"/>.</param>
/// <param name="Failed">Songs that couldn't be downloaded, because of <paramref name="Error"/>.</param>
public sealed record DownloadStatus(Song? Current, int Waiting, int Failed, Exception? Error);

/// <summary>
/// Songs kept on this device: the ones the user downloaded, which stay until they are removed, and a rolling cache of
/// played ones, which makes room by dropping those not played for the longest time. The server does all converting: a
/// file is saved the way it was sent. Can be used from any thread; events are raised on any thread, too.
/// </summary>
public sealed class SongStore
{
    private sealed record Item
    {
        public required SavedSong Song { get; init; }
        /// <summary>Where the file is, below the store's folder.</summary>
        public required string File { get; init; }
        public long Size { get; init; }
        public string? Codec { get; init; }
        /// <summary>The bitrate limit it was converted for, in kbps; 0 for an original file.</summary>
        public int Limit { get; init; }
        /// <summary>The limit it was asked for with: the server may have sent the original anyway.</summary>
        public int Requested { get; init; }
        /// <summary>Downloaded by the user, rather than cached.</summary>
        public bool Downloaded { get; init; }
        public DateTimeOffset LastUsed { get; init; }
    }

    private sealed record Collection(string Server, SongCollection Info, List<string> SongIds);

    /// <param name="Leftovers">Files that still have to be deleted.</param>
    private sealed record Content(List<Item> Items, List<SavedSong> Waiting, List<Collection> Collections, List<string>? Leftovers = null);

    private const string PartialFile = ".part";
    private const string Downloads = "Downloads";
    private const string Cached = "Cache";

    private readonly string _folder;
    private readonly string _indexFile;
    private readonly Func<IReadOnlyList<Server>> _servers;

    private readonly object _lock = new();
    // By song key. In the order they were added, which is how downloads are listed.
    private readonly OrderedDictionary<string, Item> _items = [];
    private readonly List<SavedSong> _waiting = [];
    private readonly List<SavedSong> _failed = [];
    private readonly List<Collection> _collections = [];
    // The Song objects handed out, so a list that is refreshed keeps its selection.
    private readonly Dictionary<string, Song> _songs = [];
    // Files that Windows couldn't play: not used again until they are replaced.
    private readonly HashSet<string> _rejected = [];
    // Files that were in use when they should have been deleted.
    private readonly HashSet<string> _leftovers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _caching = [];
    private Exception? _error;
    private bool _working;
    private string? _downloading;
    private CancellationTokenSource? _cancel;
    private string? _playing;
    private long _cacheLimit;
    private bool _dirty;
    private bool _writing;
    private Task _saving = Task.CompletedTask;

    /// <param name="folder">Where the files are kept, in a folder for the downloads and one for the cache.</param>
    /// <param name="servers">Every server the user has set up. Songs of other servers aren't shown.</param>
    public SongStore(string folder, Func<IReadOnlyList<Server>> servers)
    {
        _folder = folder;
        _indexFile = Path.Combine(folder, "songs.json");
        _servers = servers;
        Read();
    }

    /// <summary>Songs were added or removed, or <see cref="Status"/> changed.</summary>
    public event EventHandler? Changed;
    /// <summary>These songs (see <see cref="Key"/>) got a file, another file, or lost theirs.</summary>
    public event EventHandler<IReadOnlySet<string>>? FilesChanged;
    /// <summary>The downloads stopped, and some songs are missing. <see cref="Status"/> says why.</summary>
    public event EventHandler? DownloadsFailed;

    public string DownloadFolder => Path.Combine(_folder, Downloads);
    public string CacheFolder => Path.Combine(_folder, Cached);

    /// <summary>False once an Opus file couldn't be played: songs are then asked for in MP3.</summary>
    public bool AllowOpus { get; set; } = true;

    public static string Key(Song song) => Key(song.Server.CredentialKey, song.Id);
    private static string Key(SavedSong song) => Key(song.Server, song.Id);
    private static string Key(string server, string id) => $"{server}\n{id}";

    /// <summary>How many bytes the cache may take up; 0 turns it off. Downloads don't count.</summary>
    public long CacheLimit
    {
        get { lock (_lock) { return _cacheLimit; } }
        set
        {
            lock (_lock) { _cacheLimit = value; }
            MakeRoom();
        }
    }

    public long CacheSize
    {
        get { lock (_lock) { return _items.Values.Where(i => !i.Downloaded).Sum(i => i.Size); } }
    }

    public DownloadStatus Status
    {
        get
        {
            lock (_lock)
            {
                var current = _downloading == null ? null : _waiting.FirstOrDefault(s => Key(s) == _downloading);
                return new(current == null ? null : ToSong(current), _waiting.Count, _failed.Count, _failed.Count > 0 ? _error : null);
            }
        }
    }

    /// <summary>
    /// The file to play instead of a stream, or null. A download is always used; a cached file only if it is as good
    /// as the streaming quality asks for, unless <paramref name="anyQuality"/> is set, for when the server can't be reached.
    /// </summary>
    public SongFile? Find(Song song, bool anyQuality = false)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(Key(song), out var item) || _rejected.Contains(Key(song))
                || !(item.Downloaded || anyQuality || IsGoodEnough(item, song)))
            {
                return null;
            }
            string path = Path.Combine(_folder, item.File);
            return File.Exists(path) ? new(path, item.Codec) : null;
        }
    }

    private static bool IsGoodEnough(Item item, Song song)
    {
        int wanted = SubsonicApiHelper.GetLimit(song, song.Server.MaxBitRate);
        return item.Limit == 0 || (wanted > 0 && item.Limit >= wanted) || item.Requested == song.Server.MaxBitRate;
    }

    /// <summary>The song that is playing now: its file is kept, and it is the last one to leave the cache.</summary>
    public void SetPlaying(Song? song)
    {
        string? moved = null;
        lock (_lock)
        {
            string? before = _playing;
            _playing = song == null ? null : Key(song);
            if (before != null && before != _playing && Place(before))
            {
                moved = before; // Downloaded while it played, from the cache.
                Save();
            }
            if (_playing != null && _items.TryGetValue(_playing, out var item))
            {
                _items[_playing] = item with { LastUsed = DateTimeOffset.UtcNow };
                Save();
            }
        }
        if (moved != null)
        {
            FilesChanged?.Invoke(this, ImmutableHashSet.Create(moved));
        }
        MakeRoom();
    }

    /// <summary>
    /// Windows couldn't play a song's file, so it isn't used any more. A downloaded Opus file is downloaded again, which
    /// gets an MP3 once <see cref="AllowOpus"/> is off.
    /// </summary>
    public void Reject(Song song)
    {
        bool again;
        lock (_lock)
        {
            if (!_items.TryGetValue(Key(song), out var item) || !_rejected.Add(Key(song)))
            {
                return;
            }
            again = item.Downloaded && !AllowOpus && string.Equals(item.Codec, "opus", StringComparison.OrdinalIgnoreCase);
        }
        if (again)
        {
            Download([song]);
        }
    }

    // ---- Downloads ----

    public bool IsDownloaded(Song song)
    {
        lock (_lock) { return _items.TryGetValue(Key(song), out var item) && item.Downloaded; }
    }

    /// <summary>The downloaded songs, or those of one collection, in its order.</summary>
    public List<Song> GetDownloads(Server? server = null, SongCollection? collection = null)
    {
        lock (_lock)
        {
            IEnumerable<Item> items = _items.Values;
            if (server != null && collection != null)
            {
                items = (FindCollection(server.CredentialKey, collection)?.SongIds ?? [])
                    .Select(id => _items.GetValueOrDefault(Key(server.CredentialKey, id))).OfType<Item>();
            }
            return [.. items.Where(i => i.Downloaded).Select(i => ToSong(i.Song)).OfType<Song>()];
        }
    }

    /// <summary>The albums and playlists that were downloaded, by name.</summary>
    public List<(Server Server, SongCollection Collection)> GetCollections()
    {
        lock (_lock)
        {
            return [.. from c in _collections
                       let server = FindServer(c.Server)
                       where server != null && c.SongIds.Any(id => _items.TryGetValue(Key(c.Server, id), out var item) && item.Downloaded)
                       orderby c.Info.Name
                       select (server, c.Info)];
        }
    }

    /// <summary>The size of a song's file in bytes, or 0.</summary>
    public long GetSize(Song song)
    {
        lock (_lock) { return _items.GetValueOrDefault(Key(song))?.Size ?? 0; }
    }

    /// <summary>
    /// Downloads songs in their server's download quality, one after the other. Those that are here in that quality
    /// are kept, and a different quality is replaced.
    /// </summary>
    /// <param name="collection">The album or playlist that the songs are, in this order.</param>
    public void Download(IReadOnlyList<Song> songs, SongCollection? collection = null)
    {
        HashSet<string> moved = [];
        lock (_lock)
        {
            var wanted = songs.Select(Key).ToHashSet();
            _failed.RemoveAll(s => wanted.Contains(Key(s)));
            var waiting = _waiting.Select(Key).ToHashSet();
            foreach (var song in songs)
            {
                string key = Key(song);
                if (_items.TryGetValue(key, out var item) && !_rejected.Contains(key)
                    && (item.Requested == song.Server.DownloadMaxBitRate
                        || item.Limit == SubsonicApiHelper.GetLimit(song, song.Server.DownloadMaxBitRate))
                    && File.Exists(Path.Combine(_folder, item.File)))
                {
                    if (!item.Downloaded)
                    {
                        _items.Remove(key); // Cached before: it goes to the end, like any new download.
                    }
                    _items[key] = item with { Downloaded = true };
                    if (Place(key))
                    {
                        moved.Add(key);
                    }
                }
                else if (waiting.Add(key))
                {
                    _waiting.Add(SavedSong.From(song));
                }
            }
            if (collection != null && songs.Count > 0)
            {
                string server = songs[0].Server.CredentialKey;
                _collections.RemoveAll(c => c == FindCollection(server, collection));
                _collections.Add(new(server, collection, [.. songs.Select(s => s.Id)]));
            }
            Save();
        }
        if (moved.Count > 0)
        {
            FilesChanged?.Invoke(this, moved);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        ResumeDownloads();
    }

    /// <summary>Continues with songs that were still waiting when the app closed, and tries failed ones again.</summary>
    public void ResumeDownloads(bool retryFailed = false)
    {
        lock (_lock)
        {
            if (retryFailed)
            {
                _waiting.AddRange(_failed);
                _failed.Clear();
            }
            if (_working || _waiting.Count == 0)
            {
                return;
            }
            _working = true;
        }
        _ = Task.Run(Work);
    }

    /// <summary>Forgets the songs that aren't downloaded yet.</summary>
    public void CancelDownloads()
    {
        lock (_lock)
        {
            _waiting.Clear();
            _failed.Clear();
            _cancel?.Cancel();
            Save();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Deletes downloaded songs from this device.</summary>
    public void Remove(IEnumerable<Song> songs) => Remove(songs.Select(Key).ToHashSet());

    /// <summary>Deletes an album or playlist from this device, except for songs that another downloaded one also has.</summary>
    public void Remove(Server server, SongCollection collection)
    {
        HashSet<string> keys;
        lock (_lock)
        {
            if (FindCollection(server.CredentialKey, collection) is not Collection found)
            {
                return;
            }
            _collections.Remove(found);
            keys = [.. found.SongIds.Select(id => Key(found.Server, id))];
            keys.ExceptWith(_collections.SelectMany(c => c.SongIds.Select(id => Key(c.Server, id))));
            Save();
        }
        Remove(keys);
    }

    /// <summary>Deletes everything of a server that was removed from the app.</summary>
    /// <param name="server">Its <see cref="Server.CredentialKey"/>.</param>
    public void RemoveServer(string server)
    {
        HashSet<string> keys;
        lock (_lock)
        {
            _collections.RemoveAll(c => c.Server == server);
            keys = [.. _items.Values.Select(i => i.Song).Concat(_waiting).Concat(_failed).Where(s => s.Server == server).Select(Key)];
        }
        Remove(keys);
    }

    /// <summary>Keeps the songs of a server whose address or user was edited.</summary>
    public void MoveServer(string from, string to)
    {
        if (from == to)
        {
            return;
        }
        lock (_lock)
        {
            foreach (var (key, item) in _items.Where(i => i.Value.Song.Server == from).ToList())
            {
                _items.Remove(key);
                var moved = item with { Song = item.Song with { Server = to } };
                if (!_items.TryAdd(Key(moved.Song), moved))
                {
                    _leftovers.Add(item.File);
                }
            }
            foreach (var list in new[] { _waiting, _failed })
            {
                for (int i = 0; i < list.Count; i++)
                {
                    list[i] = list[i].Server == from ? list[i] with { Server = to } : list[i];
                }
            }
            for (int i = 0; i < _collections.Count; i++)
            {
                _collections[i] = _collections[i].Server == from ? _collections[i] with { Server = to } : _collections[i];
            }
            Save();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Remove(HashSet<string> keys)
    {
        lock (_lock)
        {
            _waiting.RemoveAll(s => keys.Contains(Key(s)));
            _failed.RemoveAll(s => keys.Contains(Key(s)));
            if (_downloading != null && keys.Contains(_downloading))
            {
                _cancel?.Cancel();
            }
        }
        Drop(items => items.Where(i => keys.Contains(Key(i.Song))));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task Work()
    {
        // The last song that failed because of the connection or this device, rather than the song itself.
        string? retried = null;
        while (true)
        {
            SavedSong next;
            Song? song;
            CancellationToken cancel;
            lock (_lock)
            {
                if (_waiting.Count == 0)
                {
                    _working = false;
                    _downloading = null;
                    break;
                }
                next = _waiting[0];
                song = ToSong(next);
                if (song == null)
                {
                    _waiting.RemoveAt(0); // Its server is gone.
                    continue;
                }
                _downloading = Key(next);
                _cancel = new();
                cancel = _cancel.Token;
            }
            Changed?.Invoke(this, EventArgs.Empty);
            Exception? error = null;
            try
            {
                await Fetch(song, download: true, long.MaxValue, cancel).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            lock (_lock)
            {
                if (cancel.IsCancellationRequested)
                {
                    continue; // Taken off the list already.
                }
                bool songOnly = error is SubsonicApiException or IllegalResponseException or HttpRequestException { StatusCode: not null };
                if (error != null)
                {
                    ApiLog.Write?.Invoke($"Song {song.Id} was not downloaded: {error.GetType().Name}: {error.Message}");
                    if (!songOnly && retried != _downloading)
                    {
                        retried = _downloading;
                        continue; // Once more, in case it was a hiccup.
                    }
                    _error = error;
                }
                // Without a connection the others would fail as well, each after a long wait.
                var finished = error != null && !songOnly
                    ? _waiting.Where(s => s.Server == next.Server).ToList()
                    : _waiting.Where(s => Key(s) == _downloading).ToList();
                _waiting.RemoveAll(finished.Contains);
                if (error != null)
                {
                    _failed.AddRange(finished);
                }
                Save();
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        if (Status.Failed > 0)
        {
            DownloadsFailed?.Invoke(this, EventArgs.Empty);
        }
    }

    // ---- Cache ----

    /// <summary>
    /// Fetches a song in streaming quality into the cache, unless it is on this device already or doesn't fit.
    /// Best effort: a failure is only logged.
    /// </summary>
    public async Task Cache(Song song)
    {
        string key = Key(song);
        long limit;
        lock (_lock)
        {
            limit = _cacheLimit;
            if (limit <= 0 || _rejected.Contains(key) || Find(song) != null || _waiting.Any(s => Key(s) == key) || !_caching.Add(key))
            {
                return;
            }
        }
        try
        {
            await Fetch(song, download: false, limit, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ApiLog.Write?.Invoke($"Song {song.Id} was not cached: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            lock (_lock) { _caching.Remove(key); }
        }
        MakeRoom();
    }

    /// <summary>Empties the cache, except for a song that is playing.</summary>
    public void ClearCache() => Drop(items => items.Where(i => !i.Downloaded && Key(i.Song) != _playing));

    /// <summary>How many bytes of songs a cache limit would delete right away.</summary>
    public long GetSizeOver(long limit)
    {
        lock (_lock) { return ChooseOver(_items.Values, limit).Sum(i => i.Size); }
    }

    private void MakeRoom() => Drop(items => ChooseOver(items, _cacheLimit));

    // Call with the lock held.
    private List<Item> ChooseOver(IReadOnlyCollection<Item> items, long limit)
    {
        long over = items.Where(i => !i.Downloaded).Sum(i => i.Size) - limit;
        List<Item> dropped = [];
        foreach (var item in items.Where(i => !i.Downloaded && Key(i.Song) != _playing).OrderBy(i => i.LastUsed))
        {
            if (over <= 0)
            {
                break;
            }
            dropped.Add(item);
            over -= item.Size;
        }
        return dropped;
    }

    // ---- Files ----

    private async Task Fetch(Song song, bool download, long maxSize, CancellationToken cancel)
    {
        int requested = download ? song.Server.DownloadMaxBitRate : song.Server.MaxBitRate;
        var stream = await SubsonicApiHelper.GetStream(song, allowOpus: AllowOpus, maxBitRate: requested).ConfigureAwait(false);
        var uri = download && !stream.Transcoded ? SubsonicApiHelper.GetDownloadUri(song) : stream.Uri;

        Directory.CreateDirectory(_folder);
        string partial = Path.Combine(_folder, Guid.NewGuid().ToString("N") + PartialFile);
        try
        {
            string? type;
            long size;
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                type = await SubsonicApiHelper.FetchFile(uri, file, maxSize, cancel).ConfigureAwait(false);
                size = file.Length;
            }
            string? codec = stream.Transcoded ? stream.Codec : null;
            string extension = GetExtension(type) ?? GetExtension(codec) ?? GetExtension(song.ContentType) ?? "";
            string key = Key(song);
            string? replaced = null;
            lock (_lock)
            {
                cancel.ThrowIfCancellationRequested();
                var old = _items.GetValueOrDefault(key);
                if ((!download && (old?.Downloaded == true || _cacheLimit <= 0)) || FindServer(song.Server.CredentialKey) == null)
                {
                    return; // Downloaded or turned off meanwhile.
                }
                string name = NewName(download, song.Artist, song.Title, extension);
                File.Move(partial, Path.Combine(_folder, name));
                if (old?.Downloaded != download)
                {
                    _items.Remove(key);
                }
                _items[key] = new Item
                {
                    Song = SavedSong.From(song), File = name, Size = size, Codec = codec, Downloaded = download,
                    Limit = stream.Transcoded ? requested : 0, Requested = requested, LastUsed = DateTimeOffset.UtcNow,
                };
                _rejected.Remove(key);
                replaced = old?.File;
                Save();
            }
            FilesChanged?.Invoke(this, ImmutableHashSet.Create(key));
            Changed?.Invoke(this, EventArgs.Empty);
            Delete(replaced == null ? [] : [replaced]);
        }
        finally
        {
            Delete([Path.GetFileName(partial)]);
        }
    }

    /// <summary>
    /// Moves a song's file to the folder it belongs in, if it is in another one: a cached song that was downloaded, or
    /// one from before there were two folders. Does nothing while the file is in use; that is made up for when the app
    /// starts. Call with the lock held.
    /// </summary>
    /// <returns>Whether the file was moved.</returns>
    private bool Place(string key)
    {
        if (key == _playing || !_items.TryGetValue(key, out var item)
            || Path.GetDirectoryName(item.File) == (item.Downloaded ? Downloads : Cached))
        {
            return false;
        }
        try
        {
            string name = NewName(item.Downloaded, item.Song.Artist, item.Song.Title, Path.GetExtension(item.File));
            File.Move(Path.Combine(_folder, item.File), Path.Combine(_folder, name));
            _items[key] = item with { File = name };
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A free name that tells the user what the file is, e.g. Downloads\Artist - Title.mp3. Creates the folder.</summary>
    private string NewName(bool download, string artist, string title, string extension)
    {
        const int maxLength = 120;
        string folder = download ? Downloads : Cached;
        Directory.CreateDirectory(Path.Combine(_folder, folder));
        string text = $"{(artist.Length > 0 ? artist : "Unknown artist")} - {title}";
        text = string.Concat(text.Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '_' : c));
        if (text.Length > maxLength)
        {
            text = text[..(char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength)];
        }
        text = text.TrimEnd(' ', '.');
        for (int i = 1; ; i++)
        {
            string name = Path.Combine(folder, $"{text}{(i > 1 ? $" ({i})" : "")}{extension}");
            if (!File.Exists(Path.Combine(_folder, name)) && !_leftovers.Contains(name))
            {
                return name;
            }
        }
    }

    // Windows finds out what a file is by its name first.
    private static string? GetExtension(string? type) => type?.ToLowerInvariant() switch
    {
        "mp3" or "audio/mpeg" or "audio/mp3" => ".mp3",
        "opus" or "vorbis" or "audio/ogg" or "audio/opus" or "application/ogg" => ".ogg",
        "audio/flac" or "audio/x-flac" => ".flac",
        "audio/mp4" or "audio/x-m4a" or "audio/m4a" => ".m4a",
        "audio/aac" or "audio/aacp" or "audio/x-aac" => ".aac",
        "audio/wav" or "audio/x-wav" or "audio/wave" or "audio/vnd.wave" => ".wav",
        "audio/x-ms-wma" => ".wma",
        "audio/aiff" or "audio/x-aiff" => ".aiff",
        _ => null,
    };

    /// <summary>Takes songs out of the list and deletes their files.</summary>
    /// <param name="choose">Called with the lock held.</param>
    private void Drop(Func<IReadOnlyCollection<Item>, IEnumerable<Item>> choose)
    {
        List<Item> dropped;
        lock (_lock)
        {
            dropped = [.. choose(_items.Values)];
            foreach (var item in dropped)
            {
                _items.Remove(Key(item.Song));
                _rejected.Remove(Key(item.Song));
            }
            if (dropped.Count > 0)
            {
                Save();
            }
        }
        if (dropped.Count > 0)
        {
            // First, so the player lets go of them.
            FilesChanged?.Invoke(this, dropped.Select(i => Key(i.Song)).ToHashSet());
            Changed?.Invoke(this, EventArgs.Empty);
        }
        Delete(dropped.Select(i => i.File));
    }

    /// <summary>Deletes files; one that is in use is tried again the next time, or when the app starts.</summary>
    private void Delete(IEnumerable<string> files)
    {
        lock (_lock)
        {
            _leftovers.UnionWith(files);
            _leftovers.RemoveWhere(file =>
            {
                try
                {
                    File.Delete(Path.Combine(_folder, file));
                    return true;
                }
                catch (DirectoryNotFoundException)
                {
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            });
            if (_leftovers.Count > 0)
            {
                Save();
            }
        }
    }

    private void Read()
    {
        if (!Directory.Exists(_folder))
        {
            return;
        }
        try
        {
            var files = Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(_folder, f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<string> leftovers = [];
            if (File.Exists(_indexFile))
            {
                var content = JsonSerializer.Deserialize<Content>(File.ReadAllText(_indexFile)) ?? new([], [], []);
                foreach (var item in content.Items.Where(i => files.Contains(i.File)))
                {
                    _items[Key(item.Song)] = item;
                }
                _waiting.AddRange(content.Waiting);
                _collections.AddRange(content.Collections);
                leftovers = content.Leftovers ?? [];
            }
            // What was left when the app closed in the middle of something. In the two folders, which the user can open,
            // only files that are known to be the app's own are deleted.
            leftovers.AddRange(files.Where(f => Path.GetDirectoryName(f) == "" && f != Path.GetFileName(_indexFile)));
            Delete(leftovers.Except(_items.Values.Select(i => i.File), StringComparer.OrdinalIgnoreCase));
            int moved = _items.Keys.ToList().Count(Place);
            if (moved > 0)
            {
                Save();
            }
        }
        catch (Exception ex)
        {
            // Nothing is deleted while it isn't known what belongs to the user's downloads.
            ApiLog.Write?.Invoke($"The list of downloaded songs could not be read: {ex.Message}");
        }
    }

    // Call with the lock held.
    private void Save()
    {
        _dirty = true;
        if (!_writing)
        {
            _writing = true;
            _saving = Task.Run(Write);
        }
    }

    /// <summary>Waits until every change so far is on the disk.</summary>
    public async Task Flush()
    {
        Task saving;
        lock (_lock) { saving = _saving; }
        await saving.ConfigureAwait(false);
    }

    // Changes that come while it writes are written together afterwards.
    private void Write()
    {
        while (true)
        {
            Content content;
            lock (_lock)
            {
                if (!_dirty)
                {
                    _writing = false;
                    return;
                }
                _dirty = false;
                // Failed ones are tried again the next time the app starts.
                content = new([.. _items.Values], [.. _waiting, .. _failed], [.. _collections], [.. _leftovers]);
            }
            try
            {
                // In one step, so the app ending meanwhile doesn't leave half a file.
                Directory.CreateDirectory(_folder);
                File.WriteAllText(_indexFile + ".tmp", JsonSerializer.Serialize(content));
                File.Move(_indexFile + ".tmp", _indexFile, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ApiLog.Write?.Invoke($"The list of downloaded songs could not be saved: {ex.Message}");
            }
        }
    }

    /// <summary>Keeps a song's new rating with its file, for when it is listed again.</summary>
    public void Apply(RatingChange change)
    {
        lock (_lock)
        {
            var rated = _items.Where(i => i.Value.Song.Id == change.Id && ToSong(i.Value.Song) is Song song && change.ApplyTo(song)).ToList();
            foreach (var (key, item) in rated)
            {
                _items[key] = item with { Song = item.Song with { Rating = change.Rating } };
            }
            if (rated.Count > 0)
            {
                Save();
            }
        }
    }

    // Call with the lock held.
    private Song? ToSong(SavedSong saved)
    {
        if (FindServer(saved.Server) is not Server server)
        {
            return null;
        }
        // An edited server is a new object.
        if (!_songs.TryGetValue(Key(saved), out var song) || song.Server != server)
        {
            _songs[Key(saved)] = song = saved.ToSong(server);
        }
        return song;
    }

    private Server? FindServer(string key) => _servers().FirstOrDefault(s => s.CredentialKey == key);

    private Collection? FindCollection(string server, SongCollection collection) => _collections.FirstOrDefault(
        c => c.Server == server && c.Info.Id == collection.Id && c.Info.IsPlaylist == collection.IsPlaylist);
}
