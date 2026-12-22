using System.Globalization;
using System.Text;

namespace WinSonic.Model.Api
{
    /// <summary>
    /// Reads from the radio stations themselves. These are other people's servers, so this has its own HTTP client,
    /// which never carries a music server's login.
    /// </summary>
    public static class RadioStream
    {
        private const int PlaylistLimit = 64 * 1024;
        private static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(10);
        private static readonly HttpClient Client = CreateClient();
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);

        private static HttpClient CreateClient()
        {
            var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("WinSonic");
            return client;
        }

        /// <summary>
        /// The address to play for a station. Many station addresses are .pls or .m3u files that list the stream, which
        /// Windows can't play: for those, the first stream listed. Everything else is returned as it is, including
        /// HLS playlists (which Windows plays) and addresses that can't be read here.
        /// </summary>
        public static async Task<Uri> Resolve(Uri address, CancellationToken cancel = default)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(ResolveTimeout);
            try
            {
                using var response = await Client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                var final = response.RequestMessage?.RequestUri ?? address;
                if (!response.IsSuccessStatusCode || !IsPlaylist(final, response.Content.Headers.ContentType?.MediaType))
                {
                    return address;
                }
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                var content = new byte[PlaylistLimit];
                int length = await stream.ReadAtLeastAsync(content, content.Length, throwOnEndOfStream: false, timeout.Token).ConfigureAwait(false);
                return FirstStream(Decode(content.AsSpan(0, length)), final) ?? address;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException
                || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
            {
                return address;
            }
        }

        private static bool IsPlaylist(Uri address, string? contentType)
        {
            // Some servers call any file ending in .m3u something else, so both count.
            string type = contentType?.ToLowerInvariant() ?? "";
            string path = address.AbsolutePath.ToLowerInvariant();
            return type.Contains("mpegurl") || type.Contains("scpls") || type.Contains("pls+xml")
                || path.EndsWith(".pls") || path.EndsWith(".m3u") || path.EndsWith(".m3u8");
        }

        private static Uri? FirstStream(string playlist, Uri from)
        {
            if (playlist.Contains("#EXT-X-", StringComparison.Ordinal))
            {
                return null; // HLS: the playlist itself is what to play.
            }
            var lines = playlist.Split('\n').Select(line => line.Trim().TrimStart('\uFEFF')).ToList();
            bool pls = lines.Any(line => line.Equals("[playlist]", StringComparison.OrdinalIgnoreCase));
            foreach (var line in lines)
            {
                string entry = line;
                if (pls)
                {
                    int equals = line.IndexOf('=');
                    if (equals < 0 || !line.StartsWith("File", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    entry = line[(equals + 1)..].Trim();
                }
                else if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('<') || line.StartsWith('['))
                {
                    continue;
                }
                if (Uri.TryCreate(from, entry, out var uri) && RadioStation.WebUri(uri.AbsoluteUri) != null)
                {
                    return uri;
                }
            }
            return null;
        }

        /// <summary>
        /// Follows the track titles that a station sends inside its stream (ICY metadata), until the stream ends or
        /// <paramref name="cancel"/> is used. The audio that comes with them is thrown away.
        /// </summary>
        /// <param name="onTitle">Told each new title, or "" when the station says there is none. Not called on the caller's thread.</param>
        /// <returns>False if the station doesn't send titles; the connection is then closed right away.</returns>
        public static async Task<bool> ReadTitles(Uri address, Action<string> onTitle, CancellationToken cancel)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Add("Icy-MetaData", "1");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || !response.Headers.TryGetValues("icy-metaint", out var values)
                || !int.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int interval)
                || interval <= 0)
            {
                return false;
            }
            try
            {
                using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                var audio = new byte[16 * 1024];
                var metadata = new byte[255 * 16];
                var length = new byte[1];
                string? last = null;
                while (true)
                {
                    for (int left = interval; left > 0;)
                    {
                        int read = await stream.ReadAsync(audio.AsMemory(0, Math.Min(left, audio.Length)), cancel).ConfigureAwait(false);
                        if (read == 0)
                        {
                            return true;
                        }
                        left -= read;
                    }
                    await stream.ReadExactlyAsync(length, cancel).ConfigureAwait(false);
                    int size = length[0] * 16;
                    if (size == 0)
                    {
                        continue; // Nothing changed.
                    }
                    await stream.ReadExactlyAsync(metadata.AsMemory(0, size), cancel).ConfigureAwait(false);
                    string? title = ParseTitle(Decode(metadata.AsSpan(0, size)));
                    if (title != null && title != last)
                    {
                        last = title;
                        onTitle(title);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                return true; // The connection dropped; the station does send titles.
            }
        }

        // Stations don't say how their text is encoded: UTF-8 when it is valid as that, else the older Latin-1.
        private static string Decode(ReadOnlySpan<byte> bytes)
        {
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(bytes);
            }
        }

        /// <summary>The title in e.g. StreamTitle='Artist - Don't Stop';StreamUrl='';, or null if there is none.</summary>
        private static string? ParseTitle(string metadata)
        {
            const string key = "StreamTitle='";
            int start = metadata.IndexOf(key, StringComparison.Ordinal);
            if (start < 0)
            {
                return null;
            }
            start += key.Length;
            // Titles hold apostrophes, so the end is the quote before the next field, or the last one.
            int end = metadata.IndexOf("';Stream", start, StringComparison.Ordinal);
            if (end < 0)
            {
                end = metadata.LastIndexOf("';", StringComparison.Ordinal);
            }
            return end < start ? null : metadata[start..end].Trim();
        }
    }
}
