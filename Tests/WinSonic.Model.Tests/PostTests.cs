using FakeSubsonic;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Sending requests as forms (POST) to servers that support it, and getting by with URLs where that fails.</summary>
public class PostTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(3);
    private readonly Server _server;

    public PostTests()
    {
        _fake.Extensions = new() { ["formPost"] = [1] };
        _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);
    }

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task Login_and_search_text_stay_out_of_the_url()
    {
        await SubsonicApiHelper.Search(_server, "AC/DC & Friends #1 + más");

        var request = Assert.Single(_fake.RequestsTo("search3"));
        Assert.Equal("/rest/search3", request.Url);
        Assert.Equal("AC/DC & Friends #1 + más", request.Query["query"]);
        Assert.All(_fake.Requests, r => Assert.DoesNotContain("t=", r.Url));
    }

    [Fact]
    public async Task Long_playlists_are_created_and_changed_in_one_request()
    {
        // Creating a playlist from this many songs used to fail: the URL was too long.
        List<string> songs = [.. Enumerable.Range(1, 1000).Select(i => $"a-fairly-long-song-id-{i:D4}")];

        await SubsonicApiHelper.CreatePlaylist(_server, "Everything", songs);
        await SubsonicApiHelper.UpdatePlaylist(_server, "playlist-1", null, null, null, ["1", "0"], songs);

        Assert.Equal(songs, Assert.Single(_fake.RequestsTo("createPlaylist")).Query.GetValues("songId"));
        Assert.Equal(songs, Assert.Single(_fake.RequestsTo("updatePlaylist")).Query.GetValues("songIdToAdd"));
    }

    [Theory]
    [InlineData(PostHandling.Block)]
    [InlineData(PostHandling.LoseContent)]
    public async Task Server_behind_a_proxy_that_breaks_forms_still_works(PostHandling handling)
    {
        _fake.PostHandling = handling;

        await SubsonicApiHelper.Ping(_server);
        var songs = await SubsonicApiHelper.GetAllSongs(_server);

        Assert.Equal(3, songs.Count);
        // Tried once, then not again.
        Assert.Equal("ping", Assert.Single(_fake.Requests, r => r.Method == "POST").Endpoint);
    }

    [Fact]
    public async Task Wrong_password_is_reported_without_trying_again_in_the_url()
    {
        var server = new Server("Test", _fake.Address, _fake.Username, "wrong");

        var error = await Assert.ThrowsAsync<SubsonicApiException>(() => SubsonicApiHelper.Ping(server));

        Assert.Equal(40, error.Code);
        Assert.Equal("POST", Assert.Single(_fake.RequestsTo("ping")).Method);
    }

    [Fact]
    public async Task Long_playlist_change_on_a_classic_server_is_split_and_sent_in_order()
    {
        _fake.Extensions = null;
        List<string> songs = [.. Enumerable.Range(1, 200).Select(i => $"a-fairly-long-song-id-{i:D4}")];

        await SubsonicApiHelper.UpdatePlaylist(_server, "playlist-1", null, null, null, [], songs);

        var requests = _fake.RequestsTo("updatePlaylist").ToList();
        Assert.True(requests.Count > 1);
        Assert.All(requests, r => Assert.Equal("GET", r.Method));
        Assert.Equal(songs, requests.SelectMany(r => r.Query.GetValues("songIdToAdd")!));
    }
}
