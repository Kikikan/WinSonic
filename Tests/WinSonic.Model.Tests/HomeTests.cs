using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.ViewModels;
using static WinSonic.Model.Api.SubsonicApiHelper;

namespace WinSonic.Model.Tests;

/// <summary>The home page's album lists and random mixes.</summary>
public class HomeTests
{
    private static Server Connect(FakeSubsonicServer fake) => new("Test", fake.Address, fake.Username, fake.Password);

    private static FakeSubsonicServer WithYears(params int?[] years)
    {
        var fake = new FakeSubsonicServer();
        fake.Songs.AddRange(years.Select((year, i) => new FakeSong($"{i}", $"Song {i}", Year: year)));
        return fake;
    }

    [Fact]
    public async Task Only_decades_with_music_are_offered_newest_first()
    {
        using var first = WithYears(1989, 1990, null);
        using var second = WithYears(1999, 2010);

        var decades = await Mixes.FindDecades([Connect(first), Connect(second)]);

        Assert.Equal(["2010s", "1990s", "1980s"], decades.Select(d => d.Name));
        // Both servers have songs of the nineties, at either end of them.
        Assert.Equal([1990, 1999], (await Mixes.GetDecadeMix(decades[1])).Select(s => s.Year!.Value).Order());
        Assert.Equal([1989], (await Mixes.GetDecadeMix(decades[2])).Select(s => s.Year!.Value));
        // The second server has nothing from the eighties, so it isn't asked for a mix of them.
        Assert.DoesNotContain(second.RequestsTo("getRandomSongs"), r => r.Query["fromYear"] == "1980" && r.Query["size"] == "500");
    }

    [Fact]
    public async Task A_server_that_ignores_years_does_not_make_up_decades()
    {
        using var fake = WithYears(1994, 2003);
        fake.IgnoresYears = true;

        var decade = Assert.Single(await Mixes.FindDecades([Connect(fake)]));

        Assert.Equal("1990s", decade.Name);
        Assert.Equal(1994, Assert.Single(await Mixes.GetDecadeMix(decade)).Year);
    }

    [Fact]
    public async Task Finding_decades_fails_only_if_no_server_answers()
    {
        using var working = WithYears(1994);
        using var broken = WithYears(1985);
        broken.MissingEndpoints.Add("getRandomSongs");

        Assert.Single(await Mixes.FindDecades([Connect(broken), Connect(working)]));
        await Assert.ThrowsAnyAsync<Exception>(() => Mixes.FindDecades([Connect(broken)]));
    }

    [Fact]
    public async Task An_album_mix_keeps_albums_whole_and_in_order_and_skips_one_that_fails()
    {
        using var fake = new FakeSubsonicServer();
        for (int i = 0; i < 24; i++)
        {
            fake.Songs.Add(new FakeSong($"{i}", $"Song {i:D2}", Album: $"Album {i % 6}"));
        }
        fake.FailEndpoint("getAlbum");

        var songs = await Mixes.GetAlbumMix([Connect(fake)]);

        Assert.Equal(20, songs.Count); // 5 of the 6 albums.
        foreach (var album in songs.Chunk(4))
        {
            Assert.Single(album.Select(s => s.Album).Distinct());
            Assert.Equal(album.Select(s => s.Title).Order(), album.Select(s => s.Title));
        }
    }

    [Fact]
    public void Lists_of_two_servers_are_merged_with_albums_without_a_value_last()
    {
        static Album Create(string name, int? plays, int day, Server server) => new(new AlbumID3
        {
            Id = name, Name = name, PlayCount = plays,
            Played = day > 0 ? new DateTimeOffset(2025, 1, day, 0, 0, 0, TimeSpan.Zero) : null,
            Created = day > 0 ? new DateTimeOffset(2025, 1, day, 0, 0, 0, TimeSpan.Zero) : default,
        }, server);
        Server one = new("One", "http://one", "u", "p"), two = new("Two", "http://two", "u", "p");
        List<Album> first = [Create("A", 9, 5, one), Create("B", null, 0, one), Create("C", 2, 1, one)];
        List<Album> second = [Create("D", 5, 9, two), Create("E", null, 0, two)];

        string Merged(AlbumListType type, params List<Album>[] lists) => string.Concat(AlbumLists.Merge(type, lists).Select(a => a.Title));

        Assert.Equal("ADCBE", Merged(AlbumListType.frequent, first, second));
        Assert.Equal("DACBE", Merged(AlbumListType.recent, first, second));
        Assert.Equal("DACBE", Merged(AlbumListType.newest, first, second));
        // One server knows best.
        Assert.Equal("ABC", Merged(AlbumListType.frequent, first));
    }

    [Fact]
    public async Task A_list_shows_what_the_other_servers_have_when_one_fails()
    {
        using var working = new FakeSubsonicServer();
        working.Songs.Add(new FakeSong("1", "Song", Album: "Album"));
        using var broken = new FakeSubsonicServer();
        broken.MissingEndpoints.Add("getAlbumList2");

        Assert.Single(await AlbumLists.Load([Connect(broken), Connect(working)], AlbumListType.frequent, 5));
        await Assert.ThrowsAnyAsync<Exception>(() => AlbumLists.Load([Connect(broken)], AlbumListType.frequent, 5));
    }
}
