using WinSonic.Model;
using WinSonic.Model.Api;
using static WinSonic.Model.Api.SubsonicApiHelper;

namespace WinSonic.ViewModels;

/// <summary>A decade that has music, and the servers that have it.</summary>
public sealed record MusicDecade(int FirstYear, IReadOnlyList<Server> Sources)
{
    public int LastYear => FirstYear + 9;

    /// <summary>"1990s"</summary>
    public string Name => $"{FirstYear}s";

    public bool Has(Song song) => song.Year >= FirstYear && song.Year <= LastYear;
}

/// <summary>
/// Random music for the queue. Servers that fail are left out; the methods throw only if nothing could be loaded
/// because of it.
/// </summary>
public static class Mixes
{
    private const int FirstDecade = 1900;
    private const int AlbumCount = 20;
    // How many requests a server gets at the same time.
    private const int Parallel = 4;

    /// <summary>Random songs from the whole library. With several servers, the songs of a small one come up more often.</summary>
    public static async Task<List<Song>> GetSongMix(IReadOnlyList<Server> servers) =>
        Mix(await AlbumLists.FromServers(servers, server => GetRandomSongs(server)));

    /// <summary>Random songs from a decade.</summary>
    public static async Task<List<Song>> GetDecadeMix(MusicDecade decade)
    {
        var songs = await AlbumLists.FromServers(decade.Sources,
            server => GetRandomSongs(server, fromYear: decade.FirstYear, toYear: decade.LastYear));
        return Mix(songs.Select(list => list.Where(decade.Has)));
    }

    /// <summary>Random albums, each one whole and with its songs in order.</summary>
    public static async Task<List<Song>> GetAlbumMix(IReadOnlyList<Server> servers)
    {
        var lists = await AlbumLists.FromServers(servers, server => GetAlbumList(server, AlbumListType.random, AlbumCount));
        List<Album> albums = [.. lists.SelectMany(list => list).DistinctBy(a => (a.Server, a.Id)).Shuffle().Take(AlbumCount)];
        using var turn = new SemaphoreSlim(Parallel);
        var requests = albums.Select(album => InTurn(turn, () => GetSongs(album))).ToList();
        try
        {
            await Task.WhenAll(requests);
        }
        catch (Exception) when (requests.Any(r => r.IsCompletedSuccessfully))
        {
            // The mix is random anyway: nobody misses an album.
        }
        return [.. requests.Where(r => r.IsCompletedSuccessfully).SelectMany(r => r.Result)];
    }

    /// <summary>
    /// The decades that have music, the newest first. Found by asking for one song of each, which takes the same few
    /// requests however large the library is.
    /// </summary>
    public static async Task<List<MusicDecade>> FindDecades(IReadOnlyList<Server> servers)
    {
        var found = await AlbumLists.FromServers(servers, async server => (Server: server, Decades: await FindDecades(server)));
        return [.. found.SelectMany(f => f.Decades.Select(decade => (decade, f.Server)))
            .GroupBy(f => f.decade, f => f.Server)
            .OrderByDescending(group => group.Key)
            .Select(group => new MusicDecade(group.Key, [.. group]))];
    }

    private static async Task<List<int>> FindDecades(Server server)
    {
        using var turn = new SemaphoreSlim(Parallel);
        var requests = Enumerable.Range(0, (DateTime.Now.Year - FirstDecade) / 10 + 1)
            .Select(i => new MusicDecade(FirstDecade + i * 10, [server]))
            .Select(decade => InTurn(turn, async () =>
            {
                var songs = await GetRandomSongs(server, 1, decade.FirstYear, decade.LastYear);
                // The song's own year counts: some servers ignore the years and send any song.
                return (decade.FirstYear, HasMusic: songs.Any(decade.Has));
            }))
            .ToList();
        try
        {
            await Task.WhenAll(requests);
        }
        catch (Exception) when (requests.Any(r => r.IsCompletedSuccessfully))
        {
            // Without the decades that couldn't be asked about.
        }
        return [.. requests.Where(r => r.IsCompletedSuccessfully && r.Result.HasMusic).Select(r => r.Result.FirstYear)];
    }

    private static List<Song> Mix(IEnumerable<IEnumerable<Song>> songs) =>
        [.. songs.SelectMany(list => list).DistinctBy(s => (s.Server, s.Id)).Shuffle()];

    private static async Task<T> InTurn<T>(SemaphoreSlim turn, Func<Task<T>> request)
    {
        await turn.WaitAsync();
        try
        {
            return await request();
        }
        finally
        {
            turn.Release();
        }
    }
}
