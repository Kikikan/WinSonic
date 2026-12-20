using FakeSubsonic;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Finding out which optional OpenSubsonic features a server has.</summary>
public class ExtensionTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = new();
    private readonly Server _server;

    public ExtensionTests() => _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task Server_is_asked_once_and_without_the_login()
    {
        _fake.Extensions = new() { ["formPost"] = [1], ["songLyrics"] = [1, 2] };

        var results = await Task.WhenAll(_server.GetExtensions(), _server.GetExtensions());

        Assert.All(results, e => Assert.True(e.Supports("formPost") && e.Supports("songLyrics", 2)));
        Assert.False(results[0].Supports("formPost", version: 2));
        Assert.False(results[0].Supports("transcodeOffset"));
        var request = Assert.Single(_fake.RequestsTo("getOpenSubsonicExtensions"));
        Assert.Null(request.Query["u"] ?? request.Query["t"] ?? request.Query["s"]);
    }

    [Fact]
    public async Task Server_that_insists_on_the_login_gets_it()
    {
        _fake.Extensions = new() { ["formPost"] = [1] };
        _fake.ExtensionsNeedLogin = true; // gonic 0.23.0

        Assert.True((await _server.GetExtensions()).Supports("formPost"));
    }

    [Theory]
    [InlineData(null)] // HTTP 404
    [InlineData("""{"subsonic-response":{"status":"failed","version":"1.16.1","error":{"code":0,"message":"Unknown method"}}}""")]
    public async Task Classic_subsonic_server_has_no_extensions_and_still_works(string? answer)
    {
        if (answer != null)
        {
            _fake.RawResponses["getOpenSubsonicExtensions"] = answer;
        }

        Assert.Empty((await _server.GetExtensions()).Names);
        await _server.GetExtensions();
        await SubsonicApiHelper.Ping(_server);

        Assert.InRange(_fake.RequestsTo("getOpenSubsonicExtensions").Count(), 1, 2); // Without and with the login, then never again.
    }

    [Fact]
    public async Task Server_that_was_down_is_asked_again()
    {
        _fake.Extensions = new() { ["formPost"] = [1] };
        _fake.FailEndpoint("getOpenSubsonicExtensions");

        Assert.Empty((await _server.GetExtensions()).Names);
        Assert.True((await _server.GetExtensions()).Supports("formPost"));
    }
}
