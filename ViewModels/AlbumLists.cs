using WinSonic.Model;
using WinSonic.Model.Api;
using static WinSonic.Model.Api.SubsonicApiHelper;

namespace WinSonic.ViewModels;

/// <summary>The start of an album list, such as the most played ones, from several servers together.</summary>
public static class AlbumLists
{
    /// <summary>
    /// The first albums of a list. Servers that fail are left out; throws only if every one of them did.
    /// </summary>
    public static async Task<List<Album>> Load(IReadOnlyList<Server> servers, AlbumListType type, int count)
    {
        var lists = await FromServers(servers, server => GetAlbumList(server, type, count));
        var albums = Merge(type, lists);
        if (type == AlbumListType.highest)
        {
            albums.RemoveAll(a => a.Rating == 0); // Some servers list these too, after the rated ones.
        }
        return [.. albums.Take(count)];
    }

    /// <summary>Puts the lists of several servers in one order. A single server's list stays as it is.</summary>
    public static List<Album> Merge(AlbumListType type, IReadOnlyList<List<Album>> lists)
    {
        // Some servers repeat albums in a random list.
        var albums = lists.SelectMany(list => list).DistinctBy(a => (a.Server, a.Id));
        if (lists.Count > 1)
        {
            // Missing values sort last, and these sorts keep the order of equal albums.
            albums = type switch
            {
                AlbumListType.newest => albums.OrderByDescending(a => a.Created),
                AlbumListType.frequent => albums.OrderByDescending(a => a.PlayCount),
                AlbumListType.recent => albums.OrderByDescending(a => a.Played),
                AlbumListType.highest => albums.OrderByDescending(a => a.Rating),
                AlbumListType.random => albums.Shuffle(),
                _ => albums,
            };
        }
        return [.. albums];
    }

    /// <summary>Asks the servers at the same time. Leaves out those that fail, and throws if all of them do.</summary>
    internal static async Task<List<T>> FromServers<T>(IReadOnlyList<Server> servers, Func<Server, Task<T>> ask)
    {
        var requests = servers.Select(ask).ToList();
        try
        {
            await Task.WhenAll(requests);
        }
        catch (Exception) when (requests.Any(r => r.IsCompletedSuccessfully))
        {
            // The others' answers will do.
        }
        return [.. requests.Where(r => r.IsCompletedSuccessfully).Select(r => r.Result)];
    }
}
