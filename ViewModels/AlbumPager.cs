using WinSonic.Model.Api;
using static WinSonic.Model.Api.SubsonicApiHelper;

namespace WinSonic.ViewModels;

/// <summary>
/// Albums from several servers, a page at a time. Each server is paged on its own: one shared position would skip albums,
/// as every server only counts what it has sent itself.
/// </summary>
public class AlbumPager
{
    private sealed class Cursor(Model.Server server, string genre)
    {
        public Model.Server Server { get; } = server;
        public string Genre { get; } = genre;
        public int Offset { get; set; }
        public bool Done { get; set; }
    }

    private readonly AlbumListType _type;
    private readonly int _pageSize;
    private readonly List<Cursor> _cursors;
    private readonly HashSet<(Model.Server, string)> _added = [];

    /// <summary>The albums of the servers, in the order each server lists them.</summary>
    public AlbumPager(IEnumerable<Model.Server> servers, AlbumListType type, int pageSize)
        : this(type, pageSize, servers.Select(s => new Cursor(s, "")))
    {
    }

    /// <summary>The albums of a genre.</summary>
    public AlbumPager(MusicGenre genre, int pageSize = 24)
        : this(AlbumListType.byGenre, pageSize, genre.Sources.Select(s => new Cursor(s.Server, s.Name)))
    {
    }

    private AlbumPager(AlbumListType type, int pageSize, IEnumerable<Cursor> cursors)
    {
        _type = type;
        _pageSize = pageSize;
        _cursors = [.. cursors];
    }

    public bool HasMore => _cursors.Any(c => !c.Done);

    /// <summary>The next albums; empty once all are loaded.</summary>
    public async Task<List<Album>> NextPage()
    {
        List<Album> albums = [];
        while (albums.Count == 0 && HasMore)
        {
            foreach (var cursor in _cursors.Where(c => !c.Done))
            {
                var page = await GetAlbumList(cursor.Server, _type, _pageSize, cursor.Offset, genre: cursor.Genre);
                cursor.Offset += page.Count;
                cursor.Done = page.Count < _pageSize;
                albums.AddRange(page.Where(a => _added.Add((a.Server, a.Id))));
            }
        }
        return albums;
    }
}
