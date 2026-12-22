using FakeSubsonic;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Finding music related to a song: similar songs and the artist's top songs.</summary>
public class RelatedTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = new();
    private readonly Server _server;

    public RelatedTests()
    {
        _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);
    }

    public void Dispose() => _fake.Dispose();

    private async Task<Song> Load(string id) => (await SubsonicApiHelper.GetAllSongs(_server)).Single(s => s.Id == id);

    [Fact]
    public async Task Similar_songs_do_not_include_the_song_itself()
    {
        _fake.Songs.AddRange([new FakeSong("1", "First"), new FakeSong("2", "Second")]);

        var similar = await SubsonicApiHelper.GetSimilarSongs(await Load("1"));

        Assert.Equal(["Second"], similar.Select(s => s.Title));
    }

    [Fact]
    public async Task A_song_by_several_artists_shows_the_main_artists_top_songs()
    {
        // Asking for "Ann feat. Bob" would find nothing.
        _fake.Songs.AddRange([new FakeSong("1", "Alone", "Ann"), new FakeSong("2", "Together", "Ann", FeaturedArtist: "Bob")]);

        var top = await SubsonicApiHelper.GetTopSongs(await Load("2"));

        Assert.Equal(["Together", "Alone"], top.Select(s => s.Title));
    }

    [Fact]
    public async Task A_server_without_related_music_shows_none_but_a_failing_one_says_so()
    {
        _fake.Songs.Add(new FakeSong("1", "First"));
        var song = await Load("1");

        _fake.FailEndpoint("getSimilarSongs");
        await Assert.ThrowsAsync<HttpRequestException>(() => SubsonicApiHelper.GetSimilarSongs(song));

        _fake.MissingEndpoints.UnionWith(["getSimilarSongs", "getTopSongs"]);
        Assert.Empty(await SubsonicApiHelper.GetSimilarSongs(song));
        Assert.Empty(await SubsonicApiHelper.GetTopSongs(song));
    }
}
