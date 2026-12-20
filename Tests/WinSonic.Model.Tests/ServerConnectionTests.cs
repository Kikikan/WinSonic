using FakeSubsonic;
using WinSonic.Model;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Talking to a real-world server: unusual input, reverse proxies, wrong credentials, big libraries.</summary>
public class ServerConnectionTests
{
    [Fact]
    public async Task Search_with_special_characters_reaches_the_server_intact()
    {
        // Band and album names often contain &, /, # or +, which used to cut the query short.
        using var fake = new FakeSubsonicServer();
        var server = new Server("Test", fake.Address, fake.Username, fake.Password);

        await SubsonicApiHelper.Search(server, "AC/DC & Friends #1 + more");

        var request = Assert.Single(fake.RequestsTo("search3"));
        Assert.Equal("AC/DC & Friends #1 + more", request.Query["query"]);
    }

    [Fact]
    public async Task Server_behind_a_reverse_proxy_subpath_is_reachable()
    {
        // e.g. https://example.com/navidrome: requests must keep the subpath, for API calls and for streams.
        using var fake = FakeSubsonicServer.WithSongs(1, pathPrefix: "/navidrome");
        var server = new Server("Test", fake.Address + "/", fake.Username, fake.Password);

        await SubsonicApiHelper.Ping(server);
        var song = Assert.Single(await SubsonicApiHelper.GetAllSongs(server));
        using var stream = await new HttpClient().GetAsync(song.StreamUri);

        Assert.True(stream.IsSuccessStatusCode, $"Stream request failed: {stream.StatusCode}");
        Assert.All(fake.Requests, r => Assert.StartsWith("/navidrome/rest/", r.Path));
    }

    [Fact]
    public async Task Wrong_password_reports_the_servers_error_message()
    {
        using var fake = new FakeSubsonicServer(password: "right");
        var server = new Server("Test", fake.Address, fake.Username, "wrong");

        var error = await Assert.ThrowsAsync<SubsonicApiException>(() => SubsonicApiHelper.Ping(server));

        Assert.Equal(40, error.Code);
        Assert.Equal("Wrong username or password", error.Message);
    }

    [Fact]
    public async Task Library_larger_than_one_page_loads_completely_and_in_order()
    {
        // Servers cap how many songs one search3 call returns, so the songs page has to page through them.
        using var fake = FakeSubsonicServer.WithSongs(1234);
        var server = new Server("Test", fake.Address, fake.Username, fake.Password);

        var songs = await SubsonicApiHelper.GetAllSongs(server, pageSize: 500);

        Assert.Equal(fake.Songs.Select(s => s.Id), songs.Select(s => s.Id));
    }

    [Fact]
    public async Task Songs_load_from_a_server_that_strays_from_the_contract()
    {
        // Seen in the wild: text written as numbers, values and fields the contract doesn't list, files over 2 GB.
        using var fake = new FakeSubsonicServer();
        fake.RawResponses["search3"] = """
            {"subsonic-response":{"status":"ok","version":"1.16.1","searchResult3":{"song":[
              {"id":7,"isDir":false,"title":1979,"duration":"266","size":3000000000,"mediaType":"directory",
               "explicitStatus":"unknown","starred":"2025-01-02T03:04:05.123456789Z","somethingNew":{"a":[1]}},
              {"id":"8","isDir":false,"title":"Plain"}]}}}
            """;
        var server = new Server("Test", fake.Address, fake.Username, fake.Password);

        var songs = await SubsonicApiHelper.GetAllSongs(server);

        Assert.Equal(["1979", "Plain"], songs.Select(s => s.Title));
        Assert.Equal(("7", 266, true), (songs[0].Id, songs[0].Duration, songs[0].IsFavourite));
    }

    [Fact]
    public async Task Login_page_instead_of_a_subsonic_server_is_explained()
    {
        // A reverse proxy with its own login, or a wrong address, answers with a web page and HTTP 200.
        using var fake = new FakeSubsonicServer();
        fake.RawResponses["ping"] = "<!DOCTYPE html><html><body>Log in</body></html>";
        var server = new Server("Test", fake.Address, fake.Username, fake.Password);

        var error = await Assert.ThrowsAsync<IllegalResponseException>(() => SubsonicApiHelper.Ping(server));

        Assert.Contains("isn't a Subsonic response", error.Message);
    }
}
