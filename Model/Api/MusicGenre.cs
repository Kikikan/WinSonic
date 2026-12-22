namespace WinSonic.Model.Api
{
    /// <summary>A genre on one or more servers. Servers that call it the same, ignoring case, share one entry.</summary>
    public class MusicGenre
    {
        /// <summary>A server that has the genre, and the name as that server spells it: servers may match case.</summary>
        public record Source(Server Server, string Name);

        public string Name { get; }
        public int SongCount { get; }
        public int AlbumCount { get; }
        public IReadOnlyList<Source> Sources { get; }

        private MusicGenre(string name, int songCount, int albumCount, IReadOnlyList<Source> sources)
        {
            Name = name;
            SongCount = songCount;
            AlbumCount = albumCount;
            Sources = sources;
        }

        /// <summary>"3 albums · 41 songs"</summary>
        public string Summary => $"{Count(AlbumCount, "album")} · {Count(SongCount, "song")}";

        // What screen readers call the genre's tile.
        public override string ToString() => $"{Name}, {Summary}";

        private static string Count(int count, string what) => $"{count:N0} {what}{(count == 1 ? "" : "s")}";

        /// <summary>One entry per genre, from each server's list. Genres without a name are left out.</summary>
        public static List<MusicGenre> Merge(IEnumerable<(Server Server, Genre Genre)> genres)
        {
            return [.. genres
                .Where(g => !string.IsNullOrWhiteSpace(g.Genre.Value))
                .GroupBy(g => g.Genre.Value, StringComparer.CurrentCultureIgnoreCase)
                .Select(group => new MusicGenre(group.First().Genre.Value,
                    group.Sum(g => g.Genre.SongCount),
                    group.Sum(g => g.Genre.AlbumCount),
                    [.. group.Select(g => new Source(g.Server, g.Genre.Value)).Distinct()]))];
        }

        /// <summary>Every song of the genre, from all its servers.</summary>
        public async Task<List<Song>> GetSongs()
        {
            List<Song> songs = [];
            HashSet<(Server, string)> added = [];
            foreach (var source in Sources)
            {
                foreach (var song in await SubsonicApiHelper.GetSongsByGenre(source.Server, source.Name))
                {
                    if (added.Add((source.Server, song.Id)))
                    {
                        songs.Add(song);
                    }
                }
            }
            return songs;
        }
    }
}
