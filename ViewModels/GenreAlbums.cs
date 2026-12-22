using WinSonic.Model.Api;

namespace WinSonic.ViewModels;

/// <summary>A genre's albums, a page at a time. Each server is paged on its own.</summary>
public class GenreAlbums(MusicGenre genre, int pageSize = 24)
{
    private sealed class Cursor(MusicGenre.Source source)
    {
        public MusicGenre.Source Source { get; } = source;
        public int Offset { get; set; }
        public bool Done { get; set; }
    }

    private readonly List<Cursor> _cursors = [.. genre.Sources.Select(s => new Cursor(s))];
    private readonly HashSet<(Model.Server, string)> _added = [];

    public bool HasMore => _cursors.Any(c => !c.Done);

    /// <summary>The next albums; empty once all are loaded.</summary>
    public async Task<List<Album>> NextPage()
    {
        List<Album> albums = [];
        while (albums.Count == 0 && HasMore)
        {
            foreach (var cursor in _cursors.Where(c => !c.Done))
            {
                var page = await SubsonicApiHelper.GetAlbumList(cursor.Source.Server, SubsonicApiHelper.AlbumListType.byGenre,
                    pageSize, cursor.Offset, genre: cursor.Source.Name);
                cursor.Offset += page.Count;
                cursor.Done = page.Count < pageSize;
                albums.AddRange(page.Where(a => _added.Add((a.Server, a.Id))));
            }
        }
        return albums;
    }
}
