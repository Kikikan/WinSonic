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
        var albums = new GenreAlbums(genre, pageSize: 1);
        List<string> titles = [];
        while (albums.HasMore)
        {
            titles.AddRange((await albums.NextPage()).Select(a => a.Title));
        }
        Assert.Equal(["One", "Three", "Two"], titles.Order());
    }

    [Fact]
    public async Task A_genre_with_more_songs_than_fit_in_one_answer_loads_them_all()
    {
        using var fake = FakeSubsonicServer.WithSongs(1201, genre: "Rock");

        var genre = Assert.Single(await Genres(Connect(fake)));

        Assert.Equal(1201, (await genre.GetSongs()).Count);
    }
}
