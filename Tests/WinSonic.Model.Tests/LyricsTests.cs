using FakeSubsonic;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Getting a song's lyrics and finding what is sung at a moment of the song.</summary>
public class LyricsTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(1);
    private readonly Server _server;

    public LyricsTests()
    {
        _fake.Extensions = new() { ["songLyrics"] = [1] };
        _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);
    }

    public void Dispose() => _fake.Dispose();

    private async Task<SongLyrics?> Load(string? structuredLyrics = null)
    {
        if (structuredLyrics != null)
        {
            _fake.Lyrics["song-0001"] = structuredLyrics;
        }
        return await SubsonicApiHelper.GetLyrics(Assert.Single(await SubsonicApiHelper.GetAllSongs(_server)));
    }

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    private static List<string> CurrentLines(SongLyrics lyrics, int milliseconds) =>
        [.. lyrics.Lines.Where((_, i) => lyrics.IsCurrent(i, Ms(milliseconds))).Select(l => l.Text)];

    [Fact]
    public async Task Synced_lyrics_are_preferred_and_follow_the_song()
    {
        var lyrics = await Load("""
            [{"lang":"xxx","synced":false,"line":[{"value":"Plain"}]},
             {"lang":"xxx","synced":true,"offset":100,"line":[{"start":1100,"value":"One"},{"start":2100,"value":""},{"start":3100,"value":"Two"}]}]
            """);

        Assert.True(lyrics!.Synced);
        Assert.Empty(CurrentLines(lyrics, 999));
        Assert.Equal(["One"], CurrentLines(lyrics, 1000)); // A positive offset shows lyrics sooner.
        Assert.Equal([""], CurrentLines(lyrics, 2500));
        Assert.Equal(["Two"], CurrentLines(lyrics, 60_000));
        Assert.Null(Assert.Single(_fake.RequestsTo("getLyricsBySongId")).Query["enhanced"]);
    }

    [Fact]
    public async Task Words_light_up_one_by_one_for_every_singer()
    {
        _fake.Extensions = new() { ["songLyrics"] = [1, 2] };

        // From the contract's examples: positions are in UTF-8 bytes, so the Korean characters take three each.
        var lyrics = await Load("""
            [{"kind":"translation","lang":"eng","synced":true,"line":[{"start":0,"value":"Wrong layer"}]},
             {"kind":"main","lang":"ko","synced":true,"agents":[{"id":"a","role":"main"},{"id":"b","role":"bg"}],
              "line":[{"start":1000,"end":5000,"value":"눈을 뜬 (ooh)"},{"start":4000,"value":"Next"}],
              "cueLine":[
                {"index":0,"agentId":"a","value":"눈을 뜬","cue":[
                  {"start":1000,"end":2000,"value":"눈을","byteStart":0,"byteEnd":5},
                  {"start":2000,"end":3000,"value":"뜬","byteStart":7,"byteEnd":9}]},
                {"index":0,"agentId":"b","value":"(ooh)","cue":[{"start":1500,"value":"(ooh)","byteStart":0,"byteEnd":4}]}]}]
            """);

        Assert.Equal("true", Assert.Single(_fake.RequestsTo("getLyricsBySongId")).Query["enhanced"]);
        var voices = lyrics!.Lines[0].Voices;
        Assert.Equal(["눈을 뜬", "(ooh)"], voices.Select(v => v.Text));
        Assert.Equal([2, 0], voices.Select(v => v.SungLength(Ms(1200))));
        Assert.Equal([4, 5], voices.Select(v => v.SungLength(Ms(2500))));
        // The first line goes on while the next one has started.
        Assert.Equal(["눈을 뜬 (ooh)", "Next"], CurrentLines(lyrics, 4500));
        Assert.Equal(["Next"], CurrentLines(lyrics, 5000));
    }

    [Fact]
    public async Task Song_without_lyrics_has_none()
    {
        Assert.Null(await Load());

        _fake.RawResponses["getLyricsBySongId"] =
            """{"subsonic-response":{"status":"failed","version":"1.16.1","error":{"code":70,"message":"not found"}}}""";
        Assert.Null(await Load());
    }

    [Fact]
    public async Task Classic_server_is_asked_for_plain_lyrics_by_name()
    {
        _fake.Extensions = null;
        _fake.RawResponses["getLyrics"] =
            """{"subsonic-response":{"status":"ok","version":"1.16.1","lyrics":{"artist":"Test Artist","title":"Test Song 0001","value":"One\r\n\r\nTwo\n"}}}""";

        var lyrics = await Load();

        Assert.False(lyrics!.Synced);
        Assert.Equal(["One", "", "Two"], lyrics.Lines.Select(l => l.Text));
        var request = Assert.Single(_fake.RequestsTo("getLyrics"));
        Assert.Equal(("Test Artist", "Test Song 0001"), (request.Query["artist"], request.Query["title"]));

        _fake.RawResponses["getLyrics"] = """{"subsonic-response":{"status":"ok","version":"1.16.1","lyrics":{}}}""";
        Assert.Null(await Load());
    }
}
