using System.Text;
using FakeSubsonic;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Internet radio: the server's list of stations, and reading from the stations themselves.</summary>
public class RadioTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(1);
    private readonly Server _server;

    public RadioTests() => _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task Stations_can_be_added_changed_and_deleted()
    {
        await SubsonicApiHelper.CreateRadioStation(_server, "Jazz & Co", "http://radio.example/jazz?a=1&b=2", "http://radio.example");

        var station = Assert.Single(await SubsonicApiHelper.GetRadioStations(_server));
        Assert.Equal(("Jazz & Co", "http://radio.example/jazz?a=1&b=2", "http://radio.example"),
            (station.Name, station.StreamUrl, station.HomePageUrl));

        await SubsonicApiHelper.UpdateRadioStation(station, "Jazz", "https://radio.example/new", "");
        station = Assert.Single(await SubsonicApiHelper.GetRadioStations(_server));
        Assert.Equal(("Jazz", "https://radio.example/new", ""), (station.Name, station.StreamUrl, station.HomePageUrl));

        await SubsonicApiHelper.DeleteRadioStation(station);
        Assert.Empty(await SubsonicApiHelper.GetRadioStations(_server));
    }

    [Fact]
    public async Task A_user_who_may_not_change_stations_is_told_so_by_the_server()
    {
        _fake.StationsNeedAdmin = true;

        var error = await Assert.ThrowsAsync<SubsonicApiException>(
            () => SubsonicApiHelper.CreateRadioStation(_server, "Jazz", "http://radio.example/jazz"));

        Assert.Equal(50, error.Code);
    }

    [Theory]
    [InlineData("""{"username":"test","adminRole":true}""", true)]
    [InlineData("""{"username":"test","adminRole":false}""", false)]
    [InlineData("""{"username":"test"}""", true)]
    public async Task Managing_is_withheld_only_when_the_server_says_the_user_is_no_administrator(string user, bool expected)
    {
        _fake.RawResponses["getUser"] = """{"subsonic-response":{"status":"ok","version":"1.16.1","user":""" + user + "}}";

        Assert.Equal(expected, await SubsonicApiHelper.MayManageRadio(_server));
    }

    [Fact]
    public async Task Managing_stays_available_when_the_server_cannot_tell_who_is_an_administrator()
    {
        _fake.FailEndpoint("getUser");

        Assert.True(await SubsonicApiHelper.MayManageRadio(_server));
    }

    [Fact]
    public async Task A_server_without_internet_radio_has_no_stations()
    {
        _fake.Stations = null;

        Assert.Empty(await SubsonicApiHelper.GetRadioStations(_server));
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData(@"\\somewhere\share\song.mp3")]
    [InlineData("not an address")]
    public async Task A_station_whose_address_is_not_a_web_address_cannot_be_played(string address)
    {
        _fake.Stations!.Add(new FakeStation("1", "Odd", address, address));

        var station = Assert.Single(await SubsonicApiHelper.GetRadioStations(_server));

        Assert.Null(station.StreamUri);
        Assert.Null(station.HomePageUri);
    }

    [Theory]
    [InlineData("list.pls", "audio/x-scpls", "[playlist]\nNumberOfEntries=1\nFile1={0}\nTitle1=Live\n")]
    [InlineData("list.m3u", "audio/x-mpegurl", "#EXTM3U\r\n#EXTINF:-1,Live\r\n{0}\r\n")]
    [InlineData("list.m3u", "text/plain", "live")]
    public async Task A_playlist_address_leads_to_the_stream_it_lists(string name, string contentType, string text)
    {
        _fake.RadioFiles[name] = (contentType, text.Replace("{0}", _fake.LiveStationUrl));

        var stream = await RadioStream.Resolve(new Uri($"{_fake.Address}/radio/{name}"));

        Assert.Equal(_fake.LiveStationUrl, stream.AbsoluteUri);
    }

    [Theory]
    [InlineData("live", null)]
    [InlineData("hls.m3u8", "#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXTINF:6,\npart1.aac\n")]
    public async Task A_stream_or_HLS_address_is_played_as_it_is(string name, string? playlist)
    {
        if (playlist != null)
        {
            _fake.RadioFiles[name] = ("application/vnd.apple.mpegurl", playlist);
        }
        var address = new Uri($"{_fake.Address}/radio/{name}");

        Assert.Equal(address, await RadioStream.Resolve(address));
    }

    [Theory]
    [InlineData("Guns N' Roses - Sweet Child O' Mine", "utf-8")]
    [InlineData("Sigur Rós - Hoppípolla", "utf-8")]
    [InlineData("Édith Piaf - La Vie en rose", "iso-8859-1")]
    public async Task Track_titles_are_read_from_the_station(string title, string encoding)
    {
        _fake.StationTitle = title;
        _fake.StationTitleEncoding = Encoding.GetEncoding(encoding);
        List<string> titles = [];

        bool sendsTitles = await RadioStream.ReadTitles(new Uri(_fake.LiveStationUrl), titles.Add, CancellationToken.None);

        Assert.True(sendsTitles);
        Assert.Equal([title], titles);
    }

    [Fact]
    public async Task A_station_without_titles_is_not_read_further()
    {
        List<string> titles = [];

        Assert.False(await RadioStream.ReadTitles(new Uri(_fake.LiveStationUrl), titles.Add, CancellationToken.None));
        Assert.Empty(titles);
    }
}
