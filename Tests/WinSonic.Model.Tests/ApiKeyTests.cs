using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;

namespace WinSonic.Model.Tests;

/// <summary>Signing in with an API key (the apiKeyAuthentication extension), e.g. on Rustonic, which takes nothing else.</summary>
public class ApiKeyTests : IDisposable
{
    private const string Key = "rustonic_secret+/=";
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(3);

    public ApiKeyTests()
    {
        _fake.ApiKey = Key;
        _fake.OnlyApiKeys = true;
        _fake.Extensions = new() { ["apiKeyAuthentication"] = [1], ["formPost"] = [1] };
    }

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task Signing_in_with_a_key_finds_the_account_and_every_request_uses_the_key()
    {
        var server = Server.WithApiKey("Rustonic", _fake.Address, $" {Key} ");

        await SubsonicApiHelper.SignIn(server);
        var songs = await SubsonicApiHelper.GetAllSongs(server);
        _fake.Extensions!.Remove("formPost"); // The key also goes in URLs, for servers without forms.
        var playlists = await SubsonicApiHelper.GetPlaylists(Server.WithApiKey("Rustonic", _fake.Address, Key));

        Assert.Equal(_fake.Username, server.Username);
        Assert.Equal(3, songs.Count);
        Assert.Single(playlists);
        Assert.Contains(_fake.Requests, r => r.Method == "POST");
        Assert.Contains(_fake.Requests, r => r.Method == "GET" && r.Endpoint == "getPlaylists");
        Assert.All(_fake.Requests.Where(r => r.Endpoint != "getOpenSubsonicExtensions"), r =>
        {
            Assert.Equal(Key, r.Query["apiKey"]);
            Assert.Null(r.Query["u"] ?? r.Query["t"] ?? r.Query["s"] ?? r.Query["p"]);
        });
        Assert.Contains("apiKey=rustonic_secret%2B%2F%3D", songs[0].StreamUri.AbsoluteUri);
        Assert.DoesNotContain("u=", songs[0].StreamUri.Query);
    }

    [Fact]
    public async Task Key_is_kept_in_the_credential_store_and_works_after_a_restart()
    {
        var store = new CredentialMigrationTests.MemoryStore();
        var server = Server.WithApiKey("Rustonic", _fake.Address, Key);
        await SubsonicApiHelper.SignIn(server);
        var group = new ServerSettingGroup { CredentialStore = store };
        group.AddServer(server);

        var saved = ((ISettingGroup<List<Dictionary<string, string>>>)group).ToData();
        var restarted = new ServerSettingGroup { CredentialStore = store };
        restarted.Load(saved);

        Assert.DoesNotContain(saved[0].Values, v => v.Contains(Key));
        Assert.True(restarted.Servers[0].UsesApiKey);
        Assert.Equal(_fake.Username, restarted.Servers[0].Username);
        await SubsonicApiHelper.Ping(restarted.Servers[0]);
    }

    [Fact]
    public async Task Server_that_refuses_passwords_says_where_to_get_a_key()
    {
        var server = new Server("Rustonic", _fake.Address, _fake.Username, _fake.Password);

        var error = await Assert.ThrowsAsync<SubsonicApiException>(() => SubsonicApiHelper.SignIn(server));

        Assert.Equal(41, error.Code);
        Assert.Equal("http://localhost/account", error.HelpUrl);
    }

    [Fact]
    public async Task Wrong_key_reports_the_servers_error()
    {
        var error = await Assert.ThrowsAsync<SubsonicApiException>(
            () => SubsonicApiHelper.SignIn(Server.WithApiKey("Rustonic", _fake.Address, "rustonic_wrong")));

        Assert.Equal(44, error.Code);
    }
}
