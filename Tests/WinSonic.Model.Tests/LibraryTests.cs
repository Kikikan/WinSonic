using FakeSubsonic;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>Loading what each page shows, from a library where every kind of item exists.</summary>
public class LibraryTests : IDisposable
{
    private readonly FakeSubsonicServer _fake = FakeSubsonicServer.WithSongs(3);
    private readonly Server _server;

    public LibraryTests() => _server = new Server("Test", _fake.Address, _fake.Username, _fake.Password);

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task Albums_open_with_their_songs()
    {
        var album = Assert.Single(await SubsonicApiHelper.GetAlbumList(_server, SubsonicApiHelper.AlbumListType.newest));

        Assert.Equal(("Test Album", "Test Artist", false), (album.Title, album.Artist, album.IsFavourite));
        Assert.Equal(_fake.Songs.Select(s => s.Title), (await SubsonicApiHelper.GetSongs(album)).Select(s => s.Title));
        Assert.Equal("Album notes", (await SubsonicApiHelper.GetAlbumInfo(_server, album.Id))?.Notes);
    }

    [Fact]
    public async Task Log_shows_what_the_server_answered_but_not_the_login()
    {
        // One album with no "played" date, which is normal, and one with a date nobody can read.
        _fake.RawResponses["getAlbumList2"] = """
            {"subsonic-response":{"status":"ok","version":"1.16.1","albumList2":{"album":[
              {"id":"1","name":"Never Played","played":""},{"id":"2","name":"Odd Album","played":"yesterday"}]}}}
            """;
        List<string> log = [];
        ApiLog.Write = entry => { lock (log) { log.Add(entry); } };
        try
        {
            await SubsonicApiHelper.GetAlbumList(_server, SubsonicApiHelper.AlbumListType.newest, size: 7);
        }
        finally
        {
            ApiLog.Write = null;
        }

        // Other tests may log at the same time.
        string entry = Assert.Single(log, e => e.Contains("getAlbumList2") && e.Contains("size=7"));
        Assert.Contains("UNREADABLE played: 1 values, expected DateTimeOffset", entry);
        Assert.Contains("\"name\":\"Odd Album\"", entry);
        var sent = _fake.RequestsTo("getAlbumList2").Single().Query;
        Assert.DoesNotContain(sent["t"]!, entry);
        Assert.DoesNotContain(sent["s"]!, entry);
    }

    [Fact]
    public async Task Artists_open_with_their_albums_and_songs()
    {
        var artist = Assert.Single(await SubsonicApiHelper.GetArtists(_server));

        Assert.Equal(("Test Artist", "T"), (artist.Name, artist.Key));
        Assert.Equal("Test Album", Assert.Single((await SubsonicApiHelper.GetArtist(_server, artist.Id)).Album!).Name);
        Assert.Equal(3, (await SubsonicApiHelper.GetSongs(artist)).Count);
        Assert.Equal("Artist biography", (await SubsonicApiHelper.GetArtistInfo(_server, artist.Id))?.Biography);
    }

    [Fact]
    public async Task Playlists_open_with_their_songs()
    {
        var playlist = Assert.Single(await SubsonicApiHelper.GetPlaylists(_server));

        Assert.Equal(("Test Playlist", 3), (playlist.Name, playlist.SongCount));
        Assert.Equal(3, (await SubsonicApiHelper.GetPlaylist(_server, playlist.Id)).Songs.Count);
    }

    [Fact]
    public async Task Search_and_favourites_return_every_kind_of_item()
    {
        var (songs, artists, albums) = await SubsonicApiHelper.Search(_server, "test");
        var starred = await SubsonicApiHelper.GetStarred(_server);

        Assert.Equal((3, 1, 1), (songs.Count, artists.Count, albums.Count));
        Assert.True(Assert.Single(starred.Item3).IsFavourite);
    }
}
