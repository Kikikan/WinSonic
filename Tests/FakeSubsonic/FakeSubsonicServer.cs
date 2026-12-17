using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using System.Xml.Linq;

namespace FakeSubsonic;

/// <summary>A song in the fake library.</summary>
public record FakeSong(string Id, string Title, string Artist = "Test Artist", string Album = "Test Album", int Duration = 180);

/// <summary>A request the server received, with its query already URL-decoded.</summary>
public record FakeRequest(string Path, string Endpoint, NameValueCollection Query);

/// <summary>
/// A small Subsonic server on localhost for tests. It serves a fixed library, checks token
/// authentication like a real server, and records every request so tests can see what a client sent.
/// </summary>
public sealed class FakeSubsonicServer : IDisposable
{
    private static readonly XNamespace Ns = "http://subsonic.org/restapi";
    private readonly HttpListener _listener = new();
    private readonly string _pathPrefix;

    public string Username { get; }
    public string Password { get; }
    public List<FakeSong> Songs { get; } = [];
    public ConcurrentQueue<FakeRequest> Requests { get; } = new();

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
        int port = FreePort();
        Address = $"http://localhost:{port}{_pathPrefix}";
        _listener.Prefixes.Add($"http://localhost:{port}/");
        _listener.Start();
        _ = Task.Run(Serve);
    }

    public static FakeSubsonicServer WithSongs(int count, string pathPrefix = "")
    {
        var server = new FakeSubsonicServer(pathPrefix: pathPrefix);
        for (int i = 1; i <= count; i++)
        {
            server.Songs.Add(new FakeSong($"song-{i:D4}", $"Test Song {i:D4}"));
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
            try
            {
                Handle(context);
            }
            catch (Exception)
            {
                context.Response.StatusCode = 500;
            }
            finally
            {
                context.Response.Close();
            }
        }
    }

    private void Handle(HttpListenerContext context)
    {
        string path = context.Request.Url!.AbsolutePath;
        var query = HttpUtility.ParseQueryString(context.Request.Url.Query);
        string restPrefix = $"{_pathPrefix}/rest/";
        string endpoint = path.StartsWith(restPrefix) ? path[restPrefix.Length..].Replace(".view", "") : "";
        Requests.Enqueue(new FakeRequest(path, endpoint, query));

        if (endpoint == "")
        {
            context.Response.StatusCode = 404;
            return;
        }
        if (!IsAuthenticated(query))
        {
            WriteXml(context, Failed(40, "Wrong username or password"));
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
                WriteBytes(context, "audio/wav", SilentWav.Value);
                return;
            case "getCoverArt":
                context.Response.StatusCode = 404;
                return;
        }
        WriteXml(context, Ok(Body(endpoint, query)));
    }

    private bool IsAuthenticated(NameValueCollection query)
    {
        string salt = query["s"] ?? "";
        string expected = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(Password + salt))).ToLowerInvariant();
        return query["u"] == Username && query["t"] == expected;
    }

    private XElement? Body(string endpoint, NameValueCollection query) => endpoint switch
    {
        "search3" => new XElement(Ns + "searchResult3",
            Songs.Skip(Int("songOffset", query, 0)).Take(Int("songCount", query, 20)).Select(SongElement)),
        "getAlbumList2" => new XElement(Ns + "albumList2"),
        "getArtists" => new XElement(Ns + "artists", new XAttribute("ignoredArticles", "")),
        "getPlaylists" => new XElement(Ns + "playlists"),
        "getStarred2" => new XElement(Ns + "starred2"),
        _ => null, // ping, scrobble, star, ...: an empty "ok" response
    };

    private static XElement SongElement(FakeSong song) => new(Ns + "song",
        new XAttribute("id", song.Id), new XAttribute("isDir", "false"), new XAttribute("title", song.Title),
        new XAttribute("artist", song.Artist), new XAttribute("album", song.Album), new XAttribute("duration", song.Duration),
        new XAttribute("coverArt", song.Id), new XAttribute("contentType", "audio/wav"), new XAttribute("suffix", "wav"));

    private static int Int(string name, NameValueCollection query, int fallback) => int.TryParse(query[name], out int v) ? v : fallback;

    private static XElement Ok(XElement? body) => new(Ns + "subsonic-response",
        new XAttribute("status", "ok"), new XAttribute("version", "1.16.1"), body);

    private static XElement Failed(int code, string message) => new(Ns + "subsonic-response",
        new XAttribute("status", "failed"), new XAttribute("version", "1.16.1"),
        new XElement(Ns + "error", new XAttribute("code", code), new XAttribute("message", message)));

    private static void WriteXml(HttpListenerContext context, XElement xml) =>
        WriteBytes(context, "text/xml; charset=utf-8", Encoding.UTF8.GetBytes(xml.ToString()));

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
