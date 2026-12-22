using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.ViewModels;

namespace WinSonic.Model.Tests;

/// <summary>Browsing by genre: the list of genres, and a genre's albums and songs.</summary>
public class GenreTests
{
    private static Server Connect(FakeSubsonicServer fake) => new("Test", fake.Address, fake.Username, fake.Password);

    private static async Task<List<MusicGenre>> Genres(params Server[] servers)
    {
        List<(Server, Genre)> genres = [];
        foreach (var server in servers)
        {
            genres.AddRange((await SubsonicApiHelper.GetGenres(server)).Select(g => (server, g)));
        }
        return MusicGenre.Merge(genres);
    }

    [Fact]
    public async Task The_same_genre_on_two_servers_is_one_genre_with_the_music_of_both()
    {
        using var first = new FakeSubsonicServer();
        first.Songs.Add(new FakeSong("1", "First", Album: "One", Genre: "Rock"));
        using var second = new FakeSubsonicServer();
        second.Songs.Add(new FakeSong("1", "Second", Album: "Two", Genre: "rock"));
        second.Songs.Add(new FakeSong("2", "Third", Album: "Three", Genre: "rock"));

        var genre = Assert.Single(await Genres(Connect(first), Connect(second)));

        Assert.Equal(("Rock", 3, 3), (genre.Name, genre.SongCount, genre.AlbumCount));
        // Each server is asked for the name as it spells it.
        Assert.Equal(["First", "Second", "Third"], (await genre.GetSongs()).Select(s => s.Title));

        // Paging one album at a time must not skip any on either server.
        var albums = new AlbumPager(genre, pageSize: 1);
        List<string> titles = [];
        while (albums.HasMore)
        {
            titles.AddRange((await albums.NextPage()).Select(a => a.Title));
        }
        Assert.Equal(["One", "Three", "Two"], titles.Order());
    }

    [Fact]
    public async Task Scrolling_through_the_albums_of_two_servers_shows_every_one()
    {
        // The albums page once used the number of albums shown as the position on every server, which skipped some.
        using var first = new FakeSubsonicServer();
        using var second = new FakeSubsonicServer();
        for (int i = 1; i <= 5; i++)
        {
            first.Songs.Add(new FakeSong($"{i}", $"Song {i}", Album: $"First {i}"));
            second.Songs.Add(new FakeSong($"{i}", $"Song {i}", Album: $"Second {i}"));
        }

        var pager = new AlbumPager([Connect(first), Connect(second)], SubsonicApiHelper.AlbumListType.newest, pageSize: 2);
        List<string> titles = [];
        while (pager.HasMore)
        {
            titles.AddRange((await pager.NextPage()).Select(a => a.Title));
        }

        Assert.Equal(first.Songs.Concat(second.Songs).Select(s => s.Album).Order(), titles.Order());
    }

    [Fact]
    public async Task A_genre_with_more_songs_than_fit_in_one_answer_loads_them_all()
    {
        using var fake = FakeSubsonicServer.WithSongs(1201, genre: "Rock");

        var genre = Assert.Single(await Genres(Connect(fake)));

        Assert.Equal(1201, (await genre.GetSongs()).Count);
    }
}
