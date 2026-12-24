using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.ViewModels;

namespace WinSonic.Model.Tests;

/// <summary>Rating songs and albums.</summary>
public sealed class RatingTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(3);
    private readonly Server _server;

    public RatingTests() => _server = new("Test", _fake.Address, _fake.Username, _fake.Password);

    public void Dispose() => _fake.Dispose();

    private async Task<Song> LoadSong() => (await SubsonicApiHelper.GetAllSongs(_server))[0];

    private async Task<Album> LoadAlbum() =>
        Assert.Single(await SubsonicApiHelper.GetAlbumList(_server, SubsonicApiHelper.AlbumListType.highest, 10));

    [Fact]
    public async Task Songs_and_albums_can_be_rated_and_the_rating_removed()
    {
        foreach (var load in (Func<Task<IRated>>[])[async () => await LoadSong(), async () => await LoadAlbum()])
        {
            Assert.Equal(0, (await load()).Rating);

            await Ratings.Set(await load(), 4);
            var rated = await load();
            Assert.Equal(4, rated.Rating);

            await Ratings.Set(rated, 0);
            Assert.Equal(0, rated.Rating);
            Assert.Equal(0, (await load()).Rating);
        }
    }

    [Fact]
    public async Task A_rating_the_server_did_not_take_is_not_shown()
    {
        var song = await LoadSong();
        await Ratings.Set(song, 2);
        _fake.FailEndpoint("setRating");

        await Assert.ThrowsAnyAsync<Exception>(() => Ratings.Set(song, 5));

        Assert.Equal(2, song.Rating);
    }

    [Fact]
    public async Task Rating_a_song_updates_a_list_with_its_own_copy_of_it()
    {
        var list = new SongListViewModel(null!);
        list.Load(await SubsonicApiHelper.GetAllSongs(_server));
        List<Song> redrawn = [];
        list.SongChanged += (_, song) => redrawn.Add(song);
        EventHandler<RatingChange> apply = (_, change) => list.Apply(change);
        Ratings.Changed += apply;

        await Ratings.Set(await LoadSong(), 3);
        Ratings.Changed -= apply;

        Assert.Equal([3, 0, 0], list.Songs.Select(s => s.Rating));
        Assert.Equal([list.Songs[0]], redrawn);
    }

    [Fact]
    public async Task Highest_rated_albums_of_several_servers_are_listed_together_without_unrated_ones()
    {
        using var other = new FakeSubsonicServer();
        other.Songs.AddRange([new("a", "A", Album: "Three"), new("b", "B", Album: "Five"), new("c", "C", Album: "Unrated")]);
        var second = new Server("Other", other.Address, other.Username, other.Password);
        other.Ratings["album-Test Artist-Three"] = 3;
        other.Ratings["album-Test Artist-Five"] = 5;
        await Ratings.Set(await LoadAlbum(), 4);

        var albums = await AlbumLists.Load([_server, second], SubsonicApiHelper.AlbumListType.highest, 5);

        Assert.Equal(["Five", "Test Album", "Three"], albums.Select(a => a.Title));
    }

    [Fact]
    public async Task Average_ratings_are_only_offered_if_the_server_sends_any()
    {
        var list = new SongListViewModel(null!);
        list.Load(await SubsonicApiHelper.GetAllSongs(_server));
        Assert.False(list.HasAverageRatings);

        _fake.Songs[1] = _fake.Songs[1] with { AverageRating = 4.25 };
        list.Load(await SubsonicApiHelper.GetAllSongs(_server));

        Assert.True(list.HasAverageRatings);
        Assert.Equal([null, 4.25, null], list.Songs.Select(s => s.AverageRating));
    }

    [Fact]
    public async Task The_saved_queue_keeps_ratings_while_the_server_is_away()
    {
        string folder = Path.Combine(Path.GetTempPath(), "WinSonicTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            await Ratings.Set(await LoadSong(), 5);
            await new QueueMemory(folder).Save(new(await SubsonicApiHelper.GetAllSongs(_server), 0, TimeSpan.Zero), send: false);

            var state = await new QueueMemory(folder).Load([_server], [], TimeSpan.FromSeconds(1));

            Assert.Equal([5, 0, 0], state!.Songs.Select(s => s.Rating));
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }
}
