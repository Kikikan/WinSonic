using System.Text.Json.Nodes;
using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;

namespace WinSonic.Model.Tests;

/// <summary>Keeping streams within a server's bitrate limit: the server converts, the app only asks.</summary>
public class TranscodingTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = new();
    private readonly Server _server;

    public TranscodingTests() => _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);

    public void Dispose() => _fake.Dispose();

    private async Task<Song> Song(int bitRate = 900)
    {
        _fake.Songs.Add(new FakeSong("song-1", "One", BitRate: bitRate));
        return (await SubsonicApiHelper.GetAllSongs(_server)).Single();
    }

    [Theory]
    [InlineData(0, 900)] // No limit: the default.
    [InlineData(320, 320)] // Already within it.
    public async Task Song_that_needs_no_conversion_is_played_as_it_is(int limit, int bitRate)
    {
        _fake.Extensions = new() { ["transcoding"] = [1] };
        var song = await Song(bitRate);
        _server.MaxBitRate = limit;

        var stream = await SubsonicApiHelper.GetStream(song);

        Assert.Equal(song.StreamUri, stream.Uri);
        Assert.False(stream.Transcoded);
        Assert.Empty(_fake.RequestsTo("getTranscodeDecision"));
    }

    [Fact]
    public async Task Server_decides_how_to_convert_a_song_above_the_limit()
    {
        _fake.Extensions = new() { ["transcoding"] = [1] };
        var song = await Song();
        _server.MaxBitRate = 128;

        var stream = await SubsonicApiHelper.GetStream(song, TimeSpan.FromSeconds(61.7));

        var decision = Assert.Single(_fake.RequestsTo("getTranscodeDecision"));
        Assert.Equal(("POST", "song-1", "song"), (decision.Method, decision.Query["mediaId"], decision.Query["mediaType"]));
        var client = JsonNode.Parse(decision.Body)!;
        Assert.Equal(128_000, (int)client["maxAudioBitrate"]!); // Bits per second.
        Assert.Equal(128_000, (int)client["maxTranscodingAudioBitrate"]!);
        Assert.Equal(["opus", "mp3"], client["transcodingProfiles"]!.AsArray().Select(p => (string)p!["audioCodec"]!));

        Assert.True(stream.Transcoded && stream.CanStartAt);
        Assert.Equal(("opus", TimeSpan.FromSeconds(61)), (stream.Codec, stream.Offset));
        using var response = await new HttpClient().GetAsync(stream.Uri);
        var request = Assert.Single(_fake.RequestsTo("getTranscodeStream"));
        Assert.Equal(FakeSubsonicServer.TranscodeParams, request.Query["transcodeParams"]);
        Assert.Equal("61", request.Query["offset"]);
    }

    [Theory]
    [InlineData(true)] // The server has no Opus.
    [InlineData(false)] // Opus didn't play on this device.
    public async Task Mp3_is_used_without_opus(bool serverLacksIt)
    {
        _fake.Extensions = new() { ["transcoding"] = [1] };
        if (serverLacksIt)
        {
            _fake.TranscodeFormats = ["mp3"];
        }
        var song = await Song();
        _server.MaxBitRate = 128;

        var stream = await SubsonicApiHelper.GetStream(song, allowOpus: serverLacksIt);

        Assert.Equal("mp3", stream.Codec);
    }

    [Theory]
    [InlineData(false, true)] // No transcoding extension, but stream can start part-way.
    [InlineData(false, false)] // A classic server.
    [InlineData(true, true)] // The decision request fails.
    public async Task Stream_converts_to_mp3_when_the_server_cannot_be_asked_first(bool decisionFails, bool hasOffset)
    {
        _fake.Extensions = hasOffset ? new() { ["transcodeOffset"] = [1] } : null;
        if (decisionFails)
        {
            _fake.Extensions!["transcoding"] = [1];
            _fake.FailEndpoint("getTranscodeDecision");
        }
        var song = await Song();
        _server.MaxBitRate = 192;

        var stream = await SubsonicApiHelper.GetStream(song, TimeSpan.FromSeconds(30));

        Assert.EndsWith("/rest/stream", stream.Uri.AbsolutePath);
        Assert.Contains("format=mp3&maxBitRate=192", stream.Uri.Query);
        Assert.DoesNotContain("estimateContentLength", stream.Uri.Query); // A wrong estimate cuts songs short.
        Assert.Equal(hasOffset, stream.CanStartAt);
        Assert.Equal(hasOffset, stream.Uri.Query.Contains("timeOffset=30"));
        Assert.Equal(hasOffset ? TimeSpan.FromSeconds(30) : TimeSpan.Zero, stream.Offset);
    }

    [Fact]
    public void Quality_is_kept_when_saving_and_editing_a_server()
    {
        var settings = new ServerSettingGroup();
        _server.MaxBitRate = 160;
        settings.AddServer(_server);

        var renamed = new Server("Renamed", _server.Address, _server.Username, _server);
        settings.ReplaceServer(_server, renamed);
        var reloaded = new ServerSettingGroup();
        reloaded.Load(((ISettingGroup<List<Dictionary<string, string>>>)settings).ToData());

        Assert.Equal(160, Assert.Single(reloaded.Servers).MaxBitRate);
    }
}
