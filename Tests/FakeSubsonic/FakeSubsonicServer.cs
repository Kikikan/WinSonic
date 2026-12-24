using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;

namespace FakeSubsonic;

/// <summary>A song in the fake library.</summary>
/// <param name="Tone">How loud a tone to play, from 0 to 1, instead of silence.</param>
/// <param name="Flac">Send the tone as FLAC instead of WAV, which Windows reads differently.</param>
/// <param name="TrackGain">ReplayGain in dB, like <paramref name="AlbumGain"/>.</param>
public record FakeSong(string Id, string Title, string Artist = "Test Artist", string Album = "Test Album", int Duration = 180,
    int BitRate = 0, string? Genre = null, string? FeaturedArtist = null,
    double Tone = 0, bool Flac = false, double? TrackGain = null, double? AlbumGain = null, int? Year = null,
    double? AverageRating = null);

/// <summary>A radio station in the server's list.</summary>
public record FakeStation(string Id, string Name, string StreamUrl, string? HomePageUrl = null);

/// <summary>A public link.</summary>
/// <param name="ItemIds">Songs or albums.</param>
/// <param name="Expires">In milliseconds since 1970, or null for never.</param>
public record FakeShare(string Id, string[] ItemIds, string Description = "", long? Expires = null, int Visits = 0);

/// <summary>The play queue kept for the user.</summary>
/// <param name="Position">In milliseconds.</param>
public record FakeQueue(string[] SongIds, int Index, long Position, DateTimeOffset Changed);

/// <summary>A request the server received.</summary>
/// <param name="Query">The decoded parameters, from the URL or from a form (POST).</param>
/// <param name="Url">The path and query as sent, which is what servers and proxies write to their logs.</param>
/// <param name="Body">The content of a JSON request body, or "".</param>
public record FakeRequest(string Path, string Endpoint, NameValueCollection Query, string Method, string Url, string Body = "");

public enum PostHandling
{
    Accept,
    /// <summary>Answer with HTTP 405, like a proxy that only lets GET through.</summary>
    Block,
    /// <summary>Ignore the form's content, like a redirect that turns the POST into a GET.</summary>
    LoseContent,
}

/// <summary>
/// A small Subsonic server on localhost for tests. It serves a fixed library, checks token
/// authentication like a real server, and records every request so tests can see what a client sent.
/// </summary>
public sealed class FakeSubsonicServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly string _pathPrefix;

    public string Username { get; }
    public string Password { get; }
    public List<FakeSong> Songs { get; } = [];
    public ConcurrentQueue<FakeRequest> Requests { get; } = new();

    /// <summary>The radio stations; null for a server without internet radio, which answers with 404.</summary>
    public List<FakeStation>? Stations { get; set; } = [];

    /// <summary>Refuse to change stations, as for a user who isn't an administrator.</summary>
    public bool StationsNeedAdmin { get; set; }

    /// <summary>Song or album id → the user's rating, 1 to 5.</summary>
    public ConcurrentDictionary<string, int> Ratings { get; } = new();

    /// <summary>The public links; null for a server without sharing, which answers with 501 like Navidrome.</summary>
    public List<FakeShare>? Shares { get; set; } = [];

    /// <summary>Refuse to share, as for a user who isn't allowed to.</summary>
    public bool SharingForbidden { get; set; }

    /// <summary>When links expire that were made without a date, in milliseconds since 1970; null for never.</summary>
    public long? DefaultShareExpiry { get; set; }

    /// <summary>The track title the station at <see cref="LiveStationUrl"/> announces; null for a station without titles.</summary>
    public string? StationTitle { get; set; }

    /// <summary>The text encoding of <see cref="StationTitle"/>; older stations use Latin-1.</summary>
    public Encoding StationTitleEncoding { get; set; } = Encoding.UTF8;

    /// <summary>A radio stream that this server also hosts. It needs no login.</summary>
    public string LiveStationUrl => $"{Address}/radio/live";

    /// <summary>Path below /radio/ → the content type and text to serve there, e.g. a .pls playlist.</summary>
    public ConcurrentDictionary<string, (string ContentType, string Text)> RadioFiles { get; } = new();

    /// <summary>Endpoint → exact text to answer with instead of the usual response.</summary>
    public ConcurrentDictionary<string, string> RawResponses { get; } = new();

    /// <summary>The OpenSubsonic extensions and their versions; null for a classic Subsonic server, which answers with 404.</summary>
    public Dictionary<string, int[]>? Extensions { get; set; }

    /// <summary>Song id → its lyrics, as the JSON text of a structuredLyrics array.</summary>
    public ConcurrentDictionary<string, string> Lyrics { get; } = new();

    /// <summary>The formats getTranscodeDecision can convert to.</summary>
    public List<string> TranscodeFormats { get; set; } = ["opus", "mp3"];

    /// <summary>What getTranscodeDecision hands out for getTranscodeStream; full of characters a URL has to escape.</summary>
    public const string TranscodeParams = "p+/=&? x";

    /// <summary>What happens to forms (POST), if a client sends any.</summary>
    public PostHandling PostHandling { get; set; }

    /// <summary>An API key that signs in as <see cref="Username"/>, for servers with the apiKeyAuthentication extension.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Refuse passwords and tokens, like Rustonic, which only takes API keys.</summary>
    public bool OnlyApiKeys { get; set; }

    /// <summary>Ask for the login even where the contract says not to, like gonic does for getOpenSubsonicExtensions.</summary>
    public bool ExtensionsNeedLogin { get; set; }

    /// <summary>The saved play queue, or null.</summary>
    public FakeQueue? PlayQueue { get; set; }

    /// <summary>Refuse downloads, as for a user who isn't allowed to; streaming still works.</summary>
    public bool DownloadsForbidden { get; set; }

    /// <summary>Hang up halfway through every song sent while this is set.</summary>
    public bool CutStreams { get; set; }

    /// <summary>Answer getRandomSongs with songs of any year, whatever years were asked for.</summary>
    public bool IgnoresYears { get; set; }

    /// <summary>Endpoints this server doesn't have, which answer with 404.</summary>
    public HashSet<string> MissingEndpoints { get; } = [];

    private readonly ConcurrentDictionary<string, bool> _failingEndpoints = new();

    /// <summary>The next request to an endpoint fails with a server error.</summary>
    public void FailEndpoint(string endpoint) => _failingEndpoints[endpoint] = true;

    // Song id → how many more of its stream requests fail.
    private readonly ConcurrentDictionary<string, int> _failingStreams = new();

    /// <summary>The next <paramref name="times"/> stream requests for a song fail with a server error, like a dropped stream.</summary>
    public void FailStream(string songId, int times = 1) => _failingStreams[songId] = times;
    /// <summary>The address a client should be configured with, e.g. http://localhost:51234/navidrome</summary>
    public string Address { get; }

    /// <param name="pathPrefix">Serve under a subpath like "/navidrome", as behind a reverse proxy.</param>
    public FakeSubsonicServer(string username = "test", string password = "test", string pathPrefix = "")
    {
        Username = username;
        Password = password;
        _pathPrefix = pathPrefix.TrimEnd('/');
        (_listener, int port) = Listen();
        Address = $"http://localhost:{port}{_pathPrefix}";
        _ = Task.Run(Serve);
    }

    public static FakeSubsonicServer WithSongs(int count, string pathPrefix = "", string? genre = null)
    {
        var server = new FakeSubsonicServer(pathPrefix: pathPrefix);
        for (int i = 1; i <= count; i++)
        {
            server.Songs.Add(new FakeSong($"song-{i:D4}", $"Test Song {i:D4}", Genre: genre));
        }
        return server;
    }

    public IEnumerable<FakeRequest> RequestsTo(string endpoint) => Requests.Where(r => r.Endpoint == endpoint);

    /// <summary>Waits until a matching request arrives, for clients that call the server asynchronously.</summary>
    public async Task<FakeRequest?> WaitForRequest(Func<FakeRequest, bool> match, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var found = Requests.FirstOrDefault(match);
            if (found != null)
            {
                return found;
            }
            await Task.Delay(100);
        }
        return null;
    }

    private async Task Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (!_listener.IsListening)
            {
                return;
            }
            // At the same time, like real servers: Windows asks for another part of a song while it still gets the first one.
            _ = Task.Run(() => Answer(context));
        }
    }

    private void Answer(HttpListenerContext context)
    {
        try
        {
            Handle(context);
        }
        catch (Exception)
        {
            try
            {
                context.Response.StatusCode = 500;
            }
            catch (InvalidOperationException)
            {
                // Already being sent: the client hung up, as radio clients do once they have seen enough.
            }
        }
        finally
        {
            try
            {
                context.Response.Close();
            }
            catch (Exception ex) when (ex is HttpListenerException or InvalidOperationException)
            {
            }
        }
    }

    private void Handle(HttpListenerContext context)
    {
        string path = context.Request.Url!.AbsolutePath;
        var query = HttpUtility.ParseQueryString(context.Request.Url.Query);
        string restPrefix = $"{_pathPrefix}/rest/";
        string endpoint = path.StartsWith(restPrefix) ? path[restPrefix.Length..].Replace(".view", "") : "";
        string method = context.Request.HttpMethod;
        string body = "";
        if (method == "POST" && PostHandling == PostHandling.Accept)
        {
            using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
            string content = reader.ReadToEnd();
            if (context.Request.ContentType?.StartsWith("application/json") == true)
            {
                body = content;
            }
            else
            {
                query.Add(HttpUtility.ParseQueryString(content));
            }
        }
        Requests.Enqueue(new FakeRequest(path, endpoint, query, method, context.Request.RawUrl!, body));
        if (method == "POST" && PostHandling == PostHandling.Block)
        {
            context.Response.StatusCode = 405;
            return;
        }

        if (path.StartsWith($"{_pathPrefix}/radio/"))
        {
            ServeStation(context, path[$"{_pathPrefix}/radio/".Length..]);
            return;
        }
        if (endpoint == "" || MissingEndpoints.Contains(endpoint))
        {
            context.Response.StatusCode = 404;
            return;
        }
        if (_failingEndpoints.TryRemove(endpoint, out _))
        {
            context.Response.StatusCode = 500;
            return;
        }
        if (RawResponses.TryGetValue(endpoint, out string? raw))
        {
            WriteBytes(context, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(raw));
            return;
        }
        if (endpoint == "getOpenSubsonicExtensions" && (!ExtensionsNeedLogin || CheckLogin(query) == null))
        {
            if (Extensions == null)
            {
                context.Response.StatusCode = 404;
                return;
            }
            WriteJson(context, "ok", new()
            {
                ["openSubsonicExtensions"] = Array(Extensions.Select(e => new JsonObject
                {
                    ["name"] = e.Key, ["versions"] = new JsonArray([.. e.Value.Select(v => JsonValue.Create(v))]),
                })),
            });
            return;
        }
        if (CheckLogin(query) is JsonObject refusal)
        {
            WriteJson(context, "failed", refusal);
            return;
        }
        if (endpoint.EndsWith("InternetRadioStation") || endpoint == "getInternetRadioStations")
        {
            HandleStations(context, endpoint, query);
            return;
        }
        if (endpoint is "getShares" or "createShare" or "updateShare" or "deleteShare")
        {
            HandleShares(context, endpoint, query);
            return;
        }
        if (endpoint.Contains("PlayQueue"))
        {
            HandlePlayQueue(context, endpoint, query);
            return;
        }
        switch (endpoint)
        {
            case "stream":
                string id = context.Request.QueryString["id"] ?? "";
                if (_failingStreams.TryGetValue(id, out int failures) && failures > 0)
                {
                    _failingStreams[id] = failures - 1;
                    context.Response.StatusCode = 500;
                    return;
                }
                WriteSong(context);
                return;
            case "download" when DownloadsForbidden:
                WriteJson(context, "failed", Failed(50, "User is not authorized for the given operation."));
                return;
            case "download":
            case "getTranscodeStream":
                WriteSong(context);
                return;
            case "getTranscodeDecision":
                WriteJson(context, "ok", new() { ["transcodeDecision"] = TranscodeDecision(body) });
                return;
            case "setRating":
                SetRating(context, query);
                return;
            case "getCoverArt":
                context.Response.StatusCode = 404;
                return;
        }
        WriteJson(context, "ok", Body(endpoint, query));
    }

    private void SetRating(HttpListenerContext context, NameValueCollection query)
    {
        int rating = Int("rating", query, -1);
        if (query["id"] is not string id || rating is < 0 or > 5)
        {
            WriteJson(context, "failed", Failed(10, "Required parameter is missing"));
            return;
        }
        if (rating == 0)
        {
            Ratings.TryRemove(id, out _);
        }
        else
        {
            Ratings[id] = rating;
        }
        WriteJson(context, "ok", []);
    }

    private int? RatingOf(string id) => Ratings.TryGetValue(id, out int rating) ? rating : null;

    private void HandlePlayQueue(HttpListenerContext context, string endpoint, NameValueCollection query)
    {
        bool byIndex = endpoint.EndsWith("ByIndex");
        if (byIndex && Extensions?.ContainsKey("indexBasedQueue") != true)
        {
            context.Response.StatusCode = 404;
            return;
        }
        if (endpoint.StartsWith("save"))
        {
            string[] ids = query.GetValues("id") ?? [];
            int current = byIndex ? Int("currentIndex", query, -1) : System.Array.IndexOf(ids, query["current"]);
            if (ids.Length > 0 && current < 0)
            {
                WriteJson(context, "failed", Failed(10, "Required parameter is missing"));
                return;
            }
            PlayQueue = ids.Length == 0 ? null : new(ids, current, Int("position", query, 0), DateTimeOffset.UtcNow);
            WriteJson(context, "ok", []);
            return;
        }
        if (PlayQueue is not FakeQueue queue)
        {
            WriteJson(context, "ok", []);
            return;
        }
        var body = With(new()
        {
            ["position"] = queue.Position, ["username"] = Username, ["changed"] = queue.Changed.ToString("o"), ["changedBy"] = "test",
        }, "entry", queue.SongIds.Select(id => SongJson(Songs.First(s => s.Id == id))));
        body[byIndex ? "currentIndex" : "current"] = byIndex ? queue.Index : queue.SongIds[queue.Index];
        WriteJson(context, "ok", new() { [byIndex ? "playQueueByIndex" : "playQueue"] = body });
    }

    private void HandleStations(HttpListenerContext context, string endpoint, NameValueCollection query)
    {
        if (Stations == null)
        {
            context.Response.StatusCode = 404;
            return;
        }
        if (endpoint == "getInternetRadioStations")
        {
            WriteJson(context, "ok", new()
            {
                ["internetRadioStations"] = new JsonObject
                {
                    ["internetRadioStation"] = Array(Stations.Select(s => new JsonObject
                    {
                        ["id"] = s.Id, ["name"] = s.Name, ["streamUrl"] = s.StreamUrl, ["homePageUrl"] = s.HomePageUrl,
                    })),
                },
            });
            return;
        }
        if (StationsNeedAdmin)
        {
            WriteJson(context, "failed", Failed(50, "User is not authorized for the given operation."));
            return;
        }
        string? id = query["id"];
        int index = Stations.FindIndex(s => s.Id == id);
        string? homePage = string.IsNullOrEmpty(query["homepageUrl"]) ? null : query["homepageUrl"];
        if (endpoint == "createInternetRadioStation")
        {
            Stations.Add(new(Guid.NewGuid().ToString("N"), query["name"]!, query["streamUrl"]!, homePage));
        }
        else if (index < 0)
        {
            WriteJson(context, "failed", Failed(70, "Station not found"));
            return;
        }
        else if (endpoint == "updateInternetRadioStation")
        {
            Stations[index] = new(id!, query["name"]!, query["streamUrl"]!, homePage);
        }
        else
        {
            Stations.RemoveAt(index);
        }
        WriteJson(context, "ok", []);
    }

    private void HandleShares(HttpListenerContext context, string endpoint, NameValueCollection query)
    {
        if (Shares == null)
        {
            context.Response.StatusCode = 501;
            return;
        }
        if (SharingForbidden)
        {
            WriteJson(context, "failed", Failed(50, "User is not authorized for the given operation."));
            return;
        }
        if (endpoint == "getShares")
        {
            WriteJson(context, "ok", new() { ["shares"] = new JsonObject { ["share"] = Array(Shares.Select(ShareJson)) } });
            return;
        }
        long? expires = long.TryParse(query["expires"], out long time) && time > 0 ? time : null;
        string[] ids = query.GetValues("id") ?? [];
        if (endpoint == "createShare")
        {
            if (ids.Length == 0 || !ids.All(id => Songs.Any(s => s.Id == id || AlbumId(s) == id)))
            {
                WriteJson(context, "failed", Failed(ids.Length == 0 ? 10 : 70, "Nothing to share"));
                return;
            }
            var share = new FakeShare(Guid.NewGuid().ToString("N"), ids, query["description"] ?? "", expires ?? DefaultShareExpiry);
            Shares.Add(share);
            WriteJson(context, "ok", new() { ["shares"] = new JsonObject { ["share"] = Array([ShareJson(share)]) } });
            return;
        }
        int index = Shares.FindIndex(s => s.Id == query["id"]);
        if (index < 0)
        {
            WriteJson(context, "failed", Failed(70, "Share not found"));
            return;
        }
        if (endpoint == "updateShare")
        {
            // Like Navidrome, a value that is left out is reset.
            Shares[index] = Shares[index] with { Description = query["description"] ?? "", Expires = expires };
        }
        else
        {
            Shares.RemoveAt(index);
        }
        WriteJson(context, "ok", []);
    }

    // Like Navidrome, a shared album is one entry, not its songs.
    private JsonObject ShareJson(FakeShare share) => With(new()
    {
        ["id"] = share.Id, ["url"] = $"{Address}/share/{share.Id}", ["description"] = share.Description, ["username"] = Username,
        ["created"] = "2025-01-02T03:04:05Z", ["visitCount"] = share.Visits,
        ["expires"] = share.Expires is long time ? DateTimeOffset.FromUnixTimeMilliseconds(time).ToString("o") : null,
    }, "entry", share.ItemIds.Select(id => Songs.FirstOrDefault(s => s.Id == id) is FakeSong song
        ? SongJson(song)
        : Albums.Where(a => a.Key.Id == id).Select(a => new JsonObject { ["id"] = id, ["isDir"] = true, ["title"] = a.Key.Album }).First()));

    // What a station or the host of its playlist does, which is no part of the Subsonic API.
    private void ServeStation(HttpListenerContext context, string name)
    {
        if (RadioFiles.TryGetValue(name, out var file))
        {
            WriteBytes(context, file.ContentType, Encoding.UTF8.GetBytes(file.Text));
        }
        else if (name != "live")
        {
            context.Response.StatusCode = 404;
        }
        else if (StationTitle is string title && context.Request.Headers["Icy-MetaData"] == "1")
        {
            // A little audio, then the title, like an ICY stream; a few times over.
            const int interval = 1000;
            byte[] text = StationTitleEncoding.GetBytes($"StreamTitle='{title}';StreamUrl='';");
            var metadata = new byte[(text.Length + 15) / 16 * 16];
            text.CopyTo(metadata, 0);
            using var stream = new MemoryStream();
            for (int i = 0; i < 3; i++)
            {
                stream.Write(new byte[interval]);
                stream.WriteByte((byte)(metadata.Length / 16));
                stream.Write(metadata);
            }
            context.Response.AddHeader("icy-metaint", interval.ToString());
            WriteBytes(context, "audio/mpeg", stream.ToArray());
        }
        else
        {
            WriteBytes(context, "audio/wav", SilentWav.Value);
        }
    }

    /// <summary>The error for a request whose login is missing or wrong, or null if it is signed in.</summary>
    private JsonObject? CheckLogin(NameValueCollection query)
    {
        bool legacy = new[] { "u", "p", "t", "s" }.Any(name => query[name] != null);
        if (query["apiKey"] is string key)
        {
            return legacy ? Failed(43, "Multiple conflicting authentication mechanisms provided")
                : key != ApiKey ? Failed(44, "Invalid API key")
                : null;
        }
        if (OnlyApiKeys && legacy)
        {
            return Failed(query["p"] != null ? 42 : 41, "Token authentication is not supported. Create an API key on your account page.",
                helpUrl: "http://localhost/account");
        }
        return query["u"] == null ? Failed(10, "Required parameter 'u' is missing")
            : !IsAuthenticated(query) ? Failed(40, "Wrong username or password")
            : null;
    }

    private bool IsAuthenticated(NameValueCollection query)
    {
        string salt = query["s"] ?? "";
        string expected = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(Password + salt))).ToLowerInvariant();
        return query["u"] == Username && query["t"] == expected;
    }

    private JsonObject Body(string endpoint, NameValueCollection query) => endpoint switch
    {
        "search3" => new()
        {
            ["searchResult3"] = new JsonObject
            {
                ["song"] = Page(Songs.Select(SongJson), query, "song"),
                ["album"] = Page(Albums.Select(AlbumJson), query, "album"),
                ["artist"] = Page(Artists.Select(ArtistJson), query, "artist"),
            },
        },
        "getAlbumList2" => new()
        {
            ["albumList2"] = new JsonObject
            {
                ["album"] = Array(Albums.Where(a => query["type"] != "byGenre" || a.Any(s => s.Genre == query["genre"]))
                    .OrderByDescending(a => query["type"] == "highest" ? RatingOf(a.Key.Id) ?? 0 : 0)
                    .Skip(Int("offset", query, 0)).Take(Int("size", query, 10)).Select(AlbumJson)),
            },
        },
        "getGenres" => new()
        {
            ["genres"] = new JsonObject
            {
                ["genre"] = Array(Songs.Where(s => s.Genre != null).GroupBy(s => s.Genre!).Select(g => new JsonObject
                {
                    ["value"] = g.Key, ["songCount"] = g.Count(), ["albumCount"] = g.Select(AlbumId).Distinct().Count(),
                })),
            },
        },
        // Like real servers, at most 500 at a time.
        "getSongsByGenre" => new()
        {
            ["songsByGenre"] = new JsonObject
            {
                ["song"] = Array(Songs.Where(s => s.Genre == query["genre"])
                    .Skip(Int("offset", query, 0)).Take(Math.Min(Int("count", query, 10), 500)).Select(SongJson)),
            },
        },
        // Like real servers, at most 500. Not in random order, which would make tests random as well.
        "getRandomSongs" => new()
        {
            ["randomSongs"] = new JsonObject
            {
                ["song"] = Array(Songs.Where(s => IgnoresYears
                        || ((query["fromYear"] == null || s.Year >= Int("fromYear", query, 0))
                            && (query["toYear"] == null || s.Year <= Int("toYear", query, 0))))
                    .Take(Math.Min(Int("size", query, 10), 500)).Select(SongJson)),
            },
        },
        // Every song, the one asked about too, as some servers do.
        "getSimilarSongs" => new() { ["similarSongs"] = new JsonObject { ["song"] = Array(Songs.Take(Int("count", query, 50)).Select(SongJson)) } },
        // Most popular first, which here is the reverse of the titles' order.
        "getTopSongs" => new()
        {
            ["topSongs"] = new JsonObject
            {
                ["song"] = Array(Songs.Where(s => s.Artist == query["artist"]).Reverse().Take(Int("count", query, 50)).Select(SongJson)),
            },
        },
        "getAlbum" => new()
        {
            ["album"] = With(AlbumJson(Albums.First(a => a.Key.Id == query["id"])), "song", Songs.Where(s => AlbumId(s) == query["id"]).Select(SongJson)),
        },
        "getUser" => new() { ["user"] = new JsonObject { ["username"] = query["username"], ["adminRole"] = !StationsNeedAdmin, ["shareRole"] = !SharingForbidden } },
        "tokenInfo" => new() { ["tokenInfo"] = new JsonObject { ["username"] = Username } },
        "getAlbumInfo2" => new() { ["albumInfo"] = new JsonObject { ["notes"] = "Album notes" } },
        "getArtists" => new()
        {
            ["artists"] = new JsonObject
            {
                ["ignoredArticles"] = "",
                ["index"] = Array(Artists.GroupBy(a => a[..1]).Select(g => With(new() { ["name"] = g.Key }, "artist", g.Select(ArtistJson)))),
            },
        },
        "getArtist" => new()
        {
            ["artist"] = With(ArtistJson(Artists.First(a => ArtistId(a) == query["id"])), "album",
                Albums.Where(a => ArtistId(a.Key.Artist) == query["id"]).Select(AlbumJson)),
        },
        "getArtistInfo2" => new() { ["artistInfo2"] = new JsonObject { ["biography"] = "Artist biography" } },
        "getPlaylists" => new() { ["playlists"] = new JsonObject { ["playlist"] = Array(Songs.Count > 0 ? [PlaylistJson()] : []) } },
        "getPlaylist" => new() { ["playlist"] = With(PlaylistJson(), "entry", Songs.Select(SongJson)) },
        "getStarred2" => new()
        {
            ["starred2"] = new JsonObject
            {
                ["song"] = Array(Songs.Take(1).Select(s => { var song = SongJson(s); song["starred"] = "2025-01-02T03:04:05.123456789Z"; return song; })),
            },
        },
        // Like gonic, null instead of an empty list for a song without lyrics.
        "getLyricsBySongId" => new()
        {
            ["lyricsList"] = new JsonObject { ["structuredLyrics"] = Lyrics.TryGetValue(query["id"] ?? "", out string? lyrics) ? JsonNode.Parse(lyrics) : null },
        },
        _ => [], // ping, scrobble, star, ...: an empty "ok" response
    };

    // Converts to the first requested format this server has, like real servers.
    private JsonObject TranscodeDecision(string clientInfo)
    {
        string? codec = JsonNode.Parse(clientInfo)!["transcodingProfiles"]!.AsArray()
            .Select(profile => (string)profile!["audioCodec"]!)
            .FirstOrDefault(TranscodeFormats.Contains);
        var decision = new JsonObject { ["canDirectPlay"] = false, ["canTranscode"] = codec != null };
        if (codec != null)
        {
            decision["transcodeParams"] = TranscodeParams;
            decision["transcodeStream"] = new JsonObject { ["protocol"] = "http", ["container"] = codec, ["codec"] = codec };
        }
        return decision;
    }

    // Albums and artists follow from the songs.
    private static string ArtistId(string artist) => "artist-" + artist;
    private static string AlbumId(FakeSong song) => $"album-{song.Artist}-{song.Album}";
    private IEnumerable<string> Artists => Songs.Select(s => s.Artist).Distinct();
    private IEnumerable<IGrouping<(string Id, string Artist, string Album), FakeSong>> Albums =>
        Songs.GroupBy(s => (AlbumId(s), s.Artist, s.Album));

    private JsonObject SongJson(FakeSong song) => new()
    {
        ["artists"] = song.FeaturedArtist == null ? null : Array(new[] { song.Artist, song.FeaturedArtist }
            .Select(name => new JsonObject { ["id"] = ArtistId(name), ["name"] = name })),
        ["bitRate"] = song.BitRate > 0 ? song.BitRate : null,
        ["id"] = song.Id, ["userRating"] = RatingOf(song.Id), ["averageRating"] = song.AverageRating, ["isDir"] = false, ["title"] = song.Title,
        ["artist"] = song.FeaturedArtist == null ? song.Artist : $"{song.Artist} feat. {song.FeaturedArtist}", ["album"] = song.Album,
        ["artistId"] = ArtistId(song.Artist), ["albumId"] = AlbumId(song), ["played"] = "",
        ["genre"] = song.Genre, ["year"] = song.Year, ["duration"] = song.Duration, ["coverArt"] = song.Id, ["contentType"] = song.Flac ? "audio/flac" : "audio/wav", ["suffix"] = song.Flac ? "flac" : "wav",
        ["replayGain"] = new JsonObject { ["trackGain"] = song.TrackGain, ["albumGain"] = song.AlbumGain },
    };

    // Like some real servers, "played" is "" for something never played instead of being left out.
    private JsonObject AlbumJson(IGrouping<(string Id, string Artist, string Album), FakeSong> album) => new()
    {
        ["id"] = album.Key.Id, ["userRating"] = RatingOf(album.Key.Id), ["name"] = album.Key.Album, ["artist"] = album.Key.Artist, ["artistId"] = ArtistId(album.Key.Artist),
        ["coverArt"] = album.Key.Id, ["songCount"] = album.Count(), ["duration"] = album.Sum(s => s.Duration),
        ["created"] = "2025-01-02T03:04:05.123Z", ["played"] = "",
    };

    private JsonObject ArtistJson(string artist) => new()
    {
        ["id"] = ArtistId(artist), ["name"] = artist, ["coverArt"] = ArtistId(artist),
        ["albumCount"] = Albums.Count(a => a.Key.Artist == artist),
    };

    /// <summary>One playlist, with every song.</summary>
    private JsonObject PlaylistJson() => new()
    {
        ["id"] = "playlist-1", ["name"] = "Test Playlist", ["comment"] = "Every song", ["owner"] = Username, ["public"] = false,
        ["songCount"] = Songs.Count, ["duration"] = Songs.Sum(s => s.Duration),
        ["created"] = "2025-01-02T03:04:05Z", ["changed"] = "2025-01-02T03:04:05Z",
    };

    private static JsonArray Array(IEnumerable<JsonObject> items) => new([.. items]);

    private static JsonArray Page(IEnumerable<JsonObject> items, NameValueCollection query, string kind) =>
        Array(items.Skip(Int(kind + "Offset", query, 0)).Take(Int(kind + "Count", query, 20)));

    private static JsonObject With(JsonObject item, string name, IEnumerable<JsonObject> children)
    {
        item[name] = Array(children);
        return item;
    }

    private static int Int(string name, NameValueCollection query, int fallback) => int.TryParse(query[name], out int v) ? v : fallback;

    private static JsonObject Failed(int code, string message, string? helpUrl = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (helpUrl != null)
        {
            error["helpUrl"] = helpUrl;
        }
        return new() { ["error"] = error };
    }

    private static void WriteJson(HttpListenerContext context, string status, JsonObject body)
    {
        body["status"] = status;
        body["version"] = "1.16.1";
        body["type"] = "FakeSubsonic";
        body["serverVersion"] = "1.0";
        body["openSubsonic"] = true;
        var json = new JsonObject { ["subsonic-response"] = body };
        WriteBytes(context, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json.ToJsonString()));
    }

    private void WriteSong(HttpListenerContext context)
    {
        if (CutStreams)
        {
            context.Response.ContentType = "audio/wav";
            context.Response.ContentLength64 = SilentWav.Value.Length;
            context.Response.OutputStream.Write(SilentWav.Value, 0, SilentWav.Value.Length / 2);
            context.Response.Abort();
            return;
        }
        string? id = context.Request.QueryString["id"];
        var song = Songs.FirstOrDefault(s => s.Id == id);
        if (song is { Flac: true })
        {
            WriteRange(context, "audio/flac", ToneFlacs.GetOrAdd(song.Tone, CreateToneFlac));
            return;
        }
        WriteBytes(context, "audio/wav", song is { Tone: > 0 } ? CreateToneWav(song.Tone) : SilentWav.Value);
    }

    private static void WriteBytes(HttpListenerContext context, string contentType, byte[] bytes)
    {
        context.Response.ContentType = contentType;
        context.Response.ContentLength64 = bytes.Length;
        context.Response.OutputStream.Write(bytes);
    }

    /// <summary>
    /// Two minutes of silence (8 kHz, 8-bit mono, about 1 MB): real audio a player can open, long enough
    /// that songs don't end and advance on their own during a test.
    /// </summary>
    private static readonly Lazy<byte[]> SilentWav = new(() =>
    {
        const int sampleRate = 8000, seconds = 120, dataLength = sampleRate * seconds;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + dataLength); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sampleRate); w.Write(sampleRate); w.Write((short)1); w.Write((short)8);
        w.Write("data"u8); w.Write(dataLength);
        w.Write(Enumerable.Repeat((byte)128, dataLength).ToArray()); // 128 is silence for 8-bit audio
        return ms.ToArray();
    });

    /// <summary>Two minutes of a 440 Hz tone (8 kHz, 16-bit mono).</summary>
    private static byte[] CreateToneWav(double level)
    {
        const int sampleRate = 8000, samples = sampleRate * 120;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sampleRate); w.Write(sampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples * 2);
        for (int i = 0; i < samples; i++)
        {
            w.Write((short)(level * short.MaxValue * Math.Sin(2 * Math.PI * 440 * i / sampleRate)));
        }
        return ms.ToArray();
    }

    /// <summary>Sends the part of a file that was asked for, as real servers do for songs.</summary>
    private static void WriteRange(HttpListenerContext context, string contentType, byte[] bytes)
    {
        int from = 0, to = bytes.Length - 1;
        context.Response.AddHeader("Accept-Ranges", "bytes");
        if (context.Request.Headers["Range"] is string range)
        {
            string[] ends = range["bytes=".Length..].Split('-');
            from = int.Parse(ends[0]);
            to = ends[1] == "" ? to : Math.Min(to, int.Parse(ends[1]));
            context.Response.StatusCode = 206;
            context.Response.AddHeader("Content-Range", $"bytes {from}-{to}/{bytes.Length}");
        }
        context.Response.ContentType = contentType;
        context.Response.ContentLength64 = to - from + 1;
        context.Response.OutputStream.Write(bytes, from, to - from + 1);
    }

    private static readonly ConcurrentDictionary<double, byte[]> ToneFlacs = new();

    /// <summary>
    /// Two minutes of a 440 Hz tone (48 kHz, 16-bit stereo) in FLAC's uncompressed form. That makes 23 MB: Windows
    /// has trouble seeking only in files that take a while to load.
    /// </summary>
    private static byte[] CreateToneFlac(double level)
    {
        const int sampleRate = 48000, blockSize = 4096, blocks = sampleRate * 120 / blockSize;
        using var ms = new MemoryStream();
        ms.Write("fLaC"u8);
        ms.Write([0x80, 0, 0, 34, blockSize >> 8, 0, blockSize >> 8, 0, 0, 0, 0, 0, 0, 0]); // The last header: STREAMINFO.
        ulong format = (ulong)sampleRate << 44 | 1UL << 41 | 15UL << 36 | blocks * blockSize; // 2 channels, 16 bits.
        for (int shift = 56; shift >= 0; shift -= 8)
        {
            ms.WriteByte((byte)(format >> shift));
        }
        ms.Write(new byte[16]); // No checksum.
        for (int block = 0; block < blocks; block++)
        {
            List<byte> frame = [0xFF, 0xF8, 0xCA, 0x18, .. Encoding.UTF8.GetBytes(((char)block).ToString())];
            frame.Add((byte)Crc(frame, 8, 0x07));
            for (int channel = 0; channel < 2; channel++)
            {
                frame.Add(0x02); // The samples follow as they are.
                for (int i = 0; i < blockSize; i++)
                {
                    short sample = (short)(level * short.MaxValue * Math.Sin(2 * Math.PI * 440 * (block * blockSize + i) / sampleRate));
                    frame.Add((byte)(sample >> 8));
                    frame.Add((byte)sample);
                }
            }
            int crc = Crc(frame, 16, 0x8005);
            frame.Add((byte)(crc >> 8));
            frame.Add((byte)crc);
            ms.Write([.. frame]);
        }
        return ms.ToArray();
    }

    private static int Crc(List<byte> data, int bits, int polynomial)
    {
        int crc = 0;
        foreach (byte b in data)
        {
            crc ^= b << (bits - 8);
            for (int i = 0; i < 8; i++)
            {
                crc = (crc << 1) ^ ((crc >> (bits - 1) & 1) * polynomial);
            }
            crc &= (1 << bits) - 1;
        }
        return crc;
    }

    private static (HttpListener, int Port) Listen()
    {
        for (int attempt = 1; ; attempt++)
        {
            int port = FreePort();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://localhost:{port}/");
            try
            {
                listener.Start();
                return (listener, port);
            }
            catch (HttpListenerException) when (attempt < 10)
            {
                // Another test's server took the port in the meantime.
            }
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public void Dispose()
    {
        _listener.Stop();
        _listener.Close();
    }
}
