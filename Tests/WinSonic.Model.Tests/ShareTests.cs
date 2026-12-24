using FakeSubsonic;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Public links to songs and albums.</summary>
public class ShareTests : IDisposable
{
    private static readonly DateTimeOffset Date = new(2030, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(3);
    private readonly Server _server;

    public ShareTests() => _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task A_link_can_be_made_changed_and_deleted()
    {
        var created = await SubsonicApiHelper.CreateShare(_server, ["song-0001"], "Rock & Roll", Date);

        var link = Assert.Single(await SubsonicApiHelper.GetShares(_server));
        Assert.Equal(created?.LinkUri, link.LinkUri);
        Assert.NotNull(link.LinkUri);
        Assert.Equal(("Rock & Roll", Date), (link.Name, link.Expires));

        await SubsonicApiHelper.UpdateShare(link, "", Date.AddDays(1));
        link = Assert.Single(await SubsonicApiHelper.GetShares(_server));
        Assert.Equal(("Test Song 0001", Date.AddDays(1)), (link.Name, link.Expires));

        await SubsonicApiHelper.DeleteShare(link);
        Assert.Empty(await SubsonicApiHelper.GetShares(_server));
    }

    [Fact]
    public async Task A_link_can_be_made_to_never_expire()
    {
        var link = await SubsonicApiHelper.CreateShare(_server, ["song-0001"], "Mine", Date);

        await SubsonicApiHelper.UpdateShare(link!, link!.Description, null);

        link = Assert.Single(await SubsonicApiHelper.GetShares(_server));
        Assert.Equal("Mine", link.Description);
        Assert.Null(link.Expires);
        // Leaving it out would mean "unchanged" to some servers.
        Assert.Equal("0", Assert.Single(_fake.RequestsTo("updateShare")).Query["expires"]);
    }

    [Fact]
    public async Task The_expiry_a_server_chooses_itself_is_known()
    {
        _fake.DefaultShareExpiry = Date.ToUnixTimeMilliseconds();

        var link = await SubsonicApiHelper.CreateShare(_server, ["song-0001"], "", null);

        Assert.Null(Assert.Single(_fake.RequestsTo("createShare")).Query["expires"]);
        Assert.Equal(Date, link?.Expires);
    }

    [Fact]
    public async Task Several_songs_are_shared_in_one_link_in_their_order()
    {
        var link = await SubsonicApiHelper.CreateShare(_server, ["song-0003", "song-0001", "song-0002"], "", null);

        Assert.Equal(["song-0003", "song-0001", "song-0002"], (await SubsonicApiHelper.GetSongs(link!)).Select(s => s.Id));
        Assert.Equal(("Test Song 0003 and 2 more", "3 songs"), (link!.Name, link.Contents));
    }

    [Fact]
    public async Task A_shared_album_that_the_server_lists_as_a_whole_is_played_by_its_songs()
    {
        var link = await SubsonicApiHelper.CreateShare(_server, ["album-Test Artist-Test Album"], "", null);

        Assert.Equal(("Test Album", "1 album"), (link!.Name, link.Contents));
        Assert.Equal(["song-0001", "song-0002", "song-0003"], (await SubsonicApiHelper.GetSongs(link)).Select(s => s.Id));
    }

    [Fact]
    public async Task A_user_who_may_not_share_is_told_so_by_the_server()
    {
        _fake.SharingForbidden = true;

        var error = await Assert.ThrowsAsync<SubsonicApiException>(
            () => SubsonicApiHelper.CreateShare(_server, ["song-0001"], "", null));

        Assert.Equal(50, error.Code);
    }

    [Fact]
    public async Task A_server_without_sharing_has_no_links()
    {
        _fake.Shares = null;

        Assert.Empty(await SubsonicApiHelper.GetShares(_server));
    }

    [Theory]
    [InlineData("""{"username":"test","shareRole":true}""", true)]
    [InlineData("""{"username":"test","shareRole":false}""", false)]
    [InlineData("""{"username":"test"}""", true)]
    public async Task Sharing_is_withheld_only_when_the_server_says_the_user_may_not(string user, bool expected)
    {
        _fake.RawResponses["getUser"] = """{"subsonic-response":{"status":"ok","version":"1.16.1","user":""" + user + "}}";

        Assert.Equal(expected, await _server.MayShare());
        Assert.Equal(expected, await _server.MayShare());
        Assert.Single(_fake.RequestsTo("getUser"));
    }

    [Fact]
    public async Task Whether_the_user_may_share_is_asked_again_after_a_failure_or_on_request()
    {
        _fake.SharingForbidden = true;
        _fake.FailEndpoint("getUser");
        Assert.True(await _server.MayShare());
        Assert.False(await _server.MayShare());

        _fake.SharingForbidden = false;
        Assert.False(await _server.MayShare());
        Assert.True(await _server.MayShare(askAgain: true));
    }
}
