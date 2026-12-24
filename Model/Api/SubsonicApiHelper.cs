using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinSonic.Model.Api
{
    public class SubsonicApiHelper
    {
        private static readonly int URL_LIMIT = 2000;
        private static readonly JsonSerializerOptions RequestJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        /// <summary>Subsonic error code: a required parameter is missing.</summary>
        private const int MissingParameter = 10;
        /// <summary>Subsonic error code: the requested item doesn't exist.</summary>
        private const int NotFound = 70;
        private SubsonicApiHelper() { }

        /// <summary>Checks the connection and credentials; throws if the server can't be reached or reports an error.</summary>
        public static Task<SubsonicSuccessResponse> Ping(Server server)
        {
            return Execute<SubsonicSuccessResponse>(server, "/rest/ping", []);
        }

        /// <summary>
        /// Checks a new server's connection and credentials, like <see cref="Ping"/>. With an API key, it also asks the
        /// server whose key it is, which sets <see cref="Server.Username"/>.
        /// </summary>
        public static async Task SignIn(Server server)
        {
            await Ping(server);
            if (server.UsesApiKey)
            {
                var info = await Execute<GetTokenInfoSuccessResponse>(server, "/rest/tokenInfo", []);
                server.SetUsername(info.TokenInfo?.Username ?? "");
            }
        }

        /// <summary>Asks the server which extensions it supports. Use <see cref="Server.GetExtensions"/>, which remembers the answer.</summary>
        internal static async Task<ServerExtensions> GetExtensions(Server server)
        {
            try
            {
                GetOpenSubsonicExtensionsSuccessResponse response;
                try
                {
                    response = await Ask(Server.AnonymousParameters);
                }
                catch (Exception ex) when (ex is SubsonicApiException
                    or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                {
                    // This has to work without logging in, but gonic (as of 0.23.0) asks for the login anyway.
                    response = await Ask(server.GetParameters());
                }
                return new ServerExtensions(response.OpenSubsonicExtensions ?? []);
            }
            catch (Exception ex) when (ex is SubsonicApiException or IllegalResponseException
                || ex is HttpRequestException { StatusCode: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError })
            {
                return ServerExtensions.None; // The server answered, but doesn't know the request: it isn't an OpenSubsonic server.
            }
            catch (Exception ex)
            {
                return ServerExtensions.Unknown(ex);
            }

            Task<GetOpenSubsonicExtensionsSuccessResponse> Ask(List<(string, string)> parameters) =>
                Get<GetOpenSubsonicExtensionsSuccessResponse>(server, GetUrls("rest/getOpenSubsonicExtensions", parameters, [])[0]);
        }

        public static async Task<List<Album>> GetAlbumList(Server server, AlbumListType type, int size = 10, int offset = 0, int fromYear = -1, int toYear = -1, string genre = "")
        {
            List<(string, string)> parameters = [("type", type.ToString()), ("size", size.ToString()), ("offset", offset.ToString())];
            if (type == AlbumListType.byYear)
            {
                parameters.AddRange([("fromYear", fromYear.ToString()), ("toYear", toYear.ToString())]);
            }
            else if (type == AlbumListType.byGenre)
            {
                parameters.Add(("genre", genre));
            }
            var response = await Execute<GetAlbumList2SuccessResponse>(server, "/rest/getAlbumList2", parameters);
            return [.. (response.AlbumList2?.Album ?? []).Select(a => new Album(a, server))];
        }

        public static async Task<(List<ArtistID3>, List<Album>, List<Song>)> GetStarred(Server server)
        {
            var starred = (await Execute<GetStarred2SuccessResponse>(server, "/rest/getStarred2", [])).Starred2;
            return ([.. starred?.Artist ?? []],
                [.. (starred?.Album ?? []).Select(a => new Album(a, server))],
                [.. (starred?.Song ?? []).Select(s => new Song(s, server))]);
        }

        public static async Task<ArtistInfo2?> GetArtistInfo(Server server, string id)
        {
            var response = await Execute<GetArtistInfo2SuccessResponse>(server, "/rest/getArtistInfo2", [("id", id)]);
            return response.ArtistInfo2;
        }

        /// <summary>Songs like <paramref name="song"/>, the closest match first. Empty if the server knows none.</summary>
        public static async Task<List<Song>> GetSimilarSongs(Song song, int count = 50)
        {
            // Not getSimilarSongs2, which only takes an artist's id.
            var songs = await OrNone(async () => (await Execute<GetSimilarSongsSuccessResponse>(song.Server, "/rest/getSimilarSongs",
                [("id", song.Id), ("count", count.ToString())])).SimilarSongs?.Song);
            return [.. songs.Where(s => s.Id != song.Id).Select(s => new Song(s, song.Server))];
        }

        /// <summary>The most popular songs of a song's main artist. Empty if the server knows none.</summary>
        public static async Task<List<Song>> GetTopSongs(Song song, int count = 50)
        {
            List<(string, string)> parameters = [];
            if (song.MainArtist.Length > 0)
            {
                parameters.Add(("artist", song.MainArtist));
            }
            if (!string.IsNullOrEmpty(song.ArtistId) && (await song.Server.GetExtensions()).Supports("topSongsByArtistId"))
            {
                parameters.Add(("id", song.ArtistId));
            }
            if (parameters.Count == 0)
            {
                return [];
            }
            parameters.Add(("count", count.ToString()));
            var songs = await OrNone(async () =>
                (await Execute<GetTopSongsSuccessResponse>(song.Server, "/rest/getTopSongs", parameters)).TopSongs?.Song);
            return [.. songs.Select(s => new Song(s, song.Server))];
        }

        /// <summary>For optional requests: no songs if the server doesn't have the request, or doesn't know what was asked about.</summary>
        private static async Task<ICollection<Child>> OrNone(Func<Task<ICollection<Child>?>> request)
        {
            try
            {
                return await request() ?? [];
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                return [];
            }
        }

        /// <summary>The server doesn't have the request, or doesn't know what was asked about.</summary>
        private static bool IsNotFound(Exception ex) => ex is SubsonicApiException { Code: NotFound }
            or HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.NotImplemented };

        public static async Task<List<DetailedArtist>> GetArtists(Server server)
        {
            var rs = await Execute<GetArtistsSuccessResponse>(server, "/rest/getArtists", []);
            var artists = new List<DetailedArtist>();
            foreach (var index in rs.Artists?.Index ?? [])
            {
                // One request for the whole list. Biographies are loaded by the artist page when it opens,
                // and images come from getCoverArt, instead of a getArtistInfo2 call per artist.
                foreach (var artist in index.Artist ?? [])
                {
                    artists.Add(new DetailedArtist(server, artist, index.Name));
                }
            }
            return artists;
        }

        public static async Task<ArtistWithAlbumsID3> GetArtist(Server server, string id)
        {
            var rs = await Execute<GetArtistSuccessResponse>(server, "/rest/getArtist", [("id", id)]);
            return rs.Artist;
        }

        public static async Task<AlbumInfo?> GetAlbumInfo(Server server, string id)
        {
            var rs = await Execute<GetAlbumInfoSuccessResponse>(server, "/rest/getAlbumInfo2", [("id", id)]);
            return rs.AlbumInfo;
        }

        public static async Task<AlbumID3WithSongs> GetAlbum(Server server, string id)
        {
            var rs = await Execute<GetAlbumSuccessResponse>(server, "/rest/getAlbum", [("id", id)]);
            return rs.Album;
        }

        public static async Task<AlbumID3WithSongs> GetAlbum(Album album)
        {
            return await GetAlbum(album.Server, album.Id);
        }

        public static async Task<List<Song>> GetSongs(Album album)
        {
            return [.. ((await GetAlbum(album)).Song ?? []).Select(c => new Song(c, album.Server))];
        }

        public static async Task<List<Song>> GetSongs(DetailedArtist artist)
        {
            List<Album> albums = [];
            var artistInfo = await GetArtist(artist.Server, artist.Id);
            foreach (var album in artistInfo.Album ?? [])
            {
                Album albumObj = new(album, artist.Server);
                albums.Add(albumObj);
            }
            // Fetch the albums in parallel; Task.WhenAll keeps their order.
            var results = await Task.WhenAll(albums.Select(album => GetAlbum(album.Server, album.Id)));
            return [.. results.SelectMany(rs => (rs?.Song ?? []).Select(child => new Song(child, artist.Server)))];
        }

        /// <summary>
        /// What to play for a song: the original file, or, above the server's bitrate limit, a stream the server converts.
        /// The server picks the format where it can (the transcoding extension), and Opus is preferred over MP3.
        /// </summary>
        /// <param name="startAt">Where a converted stream should begin, because it can't be sought. Ignored for original files.</param>
        /// <param name="allowOpus">False when Opus turned out not to play on this device.</param>
        /// <param name="maxBitRate">The bitrate limit in kbps, or null for the server's streaming quality.</param>
        public static async Task<SongStream> GetStream(Song song, TimeSpan startAt = default, bool allowOpus = true, int? maxBitRate = null)
        {
            int limit = GetLimit(song, maxBitRate ?? song.Server.MaxBitRate);
            var original = SongStream.Original(song);
            if (limit == 0)
            {
                return original;
            }
            int seconds = (int)Math.Max(0, startAt.TotalSeconds);
            var extensions = await song.Server.GetExtensions();
            if (extensions.Supports("transcoding"))
            {
                try
                {
                    var decision = await GetTranscodeDecision(song, limit, allowOpus);
                    if (decision is { CanDirectPlay: false, CanTranscode: true, TranscodeParams: { Length: > 0 } transcodeParams })
                    {
                        var uri = song.Server.BuildUri("getTranscodeStream", ("mediaId", song.Id), ("mediaType", "song"),
                            ("offset", seconds.ToString()), ("transcodeParams", transcodeParams));
                        return new SongStream(uri, true, decision.TranscodeStream?.Codec, TimeSpan.FromSeconds(seconds), true);
                    }
                    if (!decision.CanDirectPlay)
                    {
                        ApiLog.Write?.Invoke($"Song {song.Id} can't be converted ({decision.ErrorReason}): playing the original.");
                    }
                    return original;
                }
                catch (Exception ex)
                {
                    ApiLog.Write?.Invoke($"No transcode decision for song {song.Id} ({ex.Message}): asking stream instead.");
                }
            }
            // The classic way. MP3, because here the client can't learn which formats the server offers.
            bool canSeek = extensions.Supports("transcodeOffset");
            List<(string, string?)> parameters = [("id", song.Id), ("format", "mp3"), ("maxBitRate", limit.ToString())];
            if (canSeek && seconds > 0)
            {
                parameters.Add(("timeOffset", seconds.ToString()));
            }
            return new SongStream(song.Server.BuildUri("stream", [.. parameters]), true, "mp3",
                TimeSpan.FromSeconds(canSeek ? seconds : 0), canSeek);
        }

        /// <summary>The bitrate a song has to be converted to for a limit in kbps, or 0 if its original file is fine.</summary>
        public static int GetLimit(Song song, int maxBitRate) =>
            maxBitRate <= 0 || (song.BitRate > 0 && song.BitRate <= maxBitRate) ? 0 : maxBitRate;

        // Its own client: a whole song may take longer than an API request is allowed to. See FetchTimeout instead.
        private static readonly HttpClient FileClient = new() { Timeout = Timeout.InfiniteTimeSpan };
        // How long the server may go without sending anything.
        private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(60);

        /// <summary>Where to download a song's original file from. The server refuses users who aren't allowed to download.</summary>
        public static Uri GetDownloadUri(Song song) => song.Server.BuildUri("download", ("id", song.Id));

        /// <summary>
        /// Saves a song's audio, from <see cref="GetStream"/> or <see cref="GetDownloadUri"/>, to <paramref name="target"/>.
        /// Throws if the server sends an error instead, or the audio doesn't arrive completely.
        /// </summary>
        /// <param name="maxSize">Gives up on a file larger than this many bytes.</param>
        /// <returns>The audio's MIME type, or null if the server didn't say.</returns>
        public static async Task<string?> FetchFile(Uri uri, Stream target, long maxSize = long.MaxValue, CancellationToken cancel = default)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(FetchTimeout);
            try
            {
                // f=json is for errors: they come with HTTP 200, in place of the audio.
                using var response = await FileClient.GetAsync($"{uri.AbsoluteUri}&f=json", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                string? type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
                if (type != null && (type.StartsWith("text/") || type is "application/json" or "application/xml"))
                {
                    SubsonicJson.ReadResponse<SubsonicSuccessResponse>(await response.Content.ReadAsStringAsync(timeout.Token));
                    throw new IllegalResponseException();
                }
                using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
                var buffer = new byte[81920];
                long size = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    timeout.CancelAfter(FetchTimeout);
                    size += read;
                    if (size > maxSize)
                    {
                        throw new IOException("The song is too large.");
                    }
                    await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                }
                // What a server sends when its converter fails.
                return size > 0 ? type : throw new IllegalResponseException();
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new TimeoutException("The server stopped sending the song.");
            }
        }

        private static async Task<TranscodeDecision> GetTranscodeDecision(Song song, int limit, bool allowOpus)
        {
            List<TranscodingProfile> profiles = [new() { Container = "mp3", AudioCodec = "mp3", Protocol = "http" }];
            if (allowOpus)
            {
                profiles.Insert(0, new() { Container = "ogg", AudioCodec = "opus", Protocol = "http" });
            }
            var client = new ClientInfo
            {
                Name = "WinSonic",
                Platform = "Windows",
                // Bits per second here, unlike stream's maxBitRate.
                MaxAudioBitrate = limit * 1000,
                MaxTranscodingAudioBitrate = limit * 1000,
                // Anything within the limit can be sent as it is.
                DirectPlayProfiles = [new() { Containers = [], AudioCodecs = [], Protocols = [] }],
                TranscodingProfiles = profiles,
            };
            string body = JsonSerializer.Serialize(client, RequestJson);
            var parameters = song.Server.GetParameters().Append(("mediaId", song.Id)).Append(("mediaType", "song"));
            string path = $"rest/getTranscodeDecision?{string.Join('&', parameters.Select(GetParameterString))}";
            var response = await ApiLog.Call($"POST {path} {body}",
                () => song.Server.Client.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json")),
                SubsonicJson.ReadResponse<TranscodeDecisionSuccessResponse>);
            return response.TranscodeDecision ?? throw new IllegalResponseException();
        }

        /// <summary>The lyrics of a song, or null if the server has none.</summary>
        public static async Task<SongLyrics?> GetLyrics(Song song)
        {
            var extensions = await song.Server.GetExtensions();
            try
            {
                if (!extensions.Supports("songLyrics") && !extensions.Supports("songLyrics", 2))
                {
                    // Classic servers only have plain text, found by name.
                    var plain = await Execute<GetLyricsSuccessResponse>(song.Server, "/rest/getLyrics", [("artist", song.Artist), ("title", song.Title)]);
                    return SongLyrics.FromText(plain.Lyrics?.Value);
                }
                List<(string, string)> parameters = [("id", song.Id)];
                if (extensions.Supports("songLyrics", 2))
                {
                    parameters.Add(("enhanced", "true")); // Word times.
                }
                var response = await Execute<GetLyricsBySongIdSuccessResponse>(song.Server, "/rest/getLyricsBySongId", parameters);
                return SongLyrics.Best(response.LyricsList?.StructuredLyrics);
            }
            catch (SubsonicApiException ex) when (ex.Code == NotFound)
            {
                return null;
            }
        }

        /// <param name="submission">false: "now playing" notification only. true: records the play (play count, last.fm/ListenBrainz scrobble).</param>
        public static async Task<bool> Scrobble(Server server, string id, bool submission = false)
        {
            await Execute<SubsonicSuccessResponse>(server, "/rest/scrobble", [("id", id), ("submission", submission ? "true" : "false")]);
            return true;
        }

        public static async Task<bool> Star(Server server, bool star, StarType type, string id)
        {
            string paramName = type switch
            {
                StarType.Artist => "artistId",
                StarType.Album => "albumId",
                _ => "id",
            };
            await Execute<SubsonicSuccessResponse>(server, "/rest/" + (!star ? "un" : "") + "star", [(paramName, id)]);
            return true;
        }

        /// <summary>Rates a song or an album.</summary>
        /// <param name="rating">1 to 5 stars, or 0 to remove the rating.</param>
        public static async Task SetRating(Server server, string id, int rating)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(rating);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(rating, 5);
            await Execute<SubsonicSuccessResponse>(server, "/rest/setRating", [("id", id), ("rating", rating.ToString())]);
        }

        public static async Task<(List<Song>, List<DetailedArtist>, List<Album>)> Search(Server server, string query = "",
            int songCount = 9999, int songOffset = 0,
            int artistCount = 9999, int artistOffset = 0,
            int albumCount = 9999, int albumOffset = 0)
        {
            var rs = await Execute<Search3SuccessResponse>(server, "/rest/search3", [("query", query),
                ("songCount", songCount.ToString()), ("songOffset", songOffset.ToString()),
                ("artistCount", artistCount.ToString()), ("artistOffset", artistOffset.ToString()),
                ("albumCount", albumCount.ToString()), ("albumOffset", albumOffset.ToString())]);
            var result = rs.SearchResult3;
            return ([.. (result?.Song ?? []).Select(s => new Song(s, server))],
                [.. (result?.Artist ?? []).Select(a => new DetailedArtist(server, a))],
                [.. (result?.Album ?? []).Select(a => new Album(a, server))]);
        }

        /// <summary>
        /// Every song on the server, fetched with search3 one page at a time, so libraries of any size load fully.
        /// </summary>
        /// <param name="progress">Told how many songs have been loaded so far, after each page.</param>
        public static async Task<List<Song>> GetAllSongs(Server server, int pageSize = 500, IProgress<int>? progress = null)
        {
            List<Song> songs = [];
            while (true)
            {
                var page = (await Search(server, songCount: pageSize, songOffset: songs.Count, artistCount: 0, albumCount: 0)).Item1;
                songs.AddRange(page);
                progress?.Report(songs.Count);
                if (page.Count < pageSize)
                {
                    return songs;
                }
            }
        }

        public static async Task<List<Genre>> GetGenres(Server server)
        {
            var rs = await Execute<GetGenresSuccessResponse>(server, "/rest/getGenres", []);
            return [.. rs.Genres?.Genre ?? []];
        }

        /// <summary>Every song of a genre, one page at a time.</summary>
        /// <param name="pageSize">500 is the most a server gives at once.</param>
        public static async Task<List<Song>> GetSongsByGenre(Server server, string genre, int pageSize = 500)
        {
            List<Song> songs = [];
            while (true)
            {
                var rs = await Execute<GetSongsByGenreSuccessResponse>(server, "/rest/getSongsByGenre",
                    [("genre", genre), ("count", pageSize.ToString()), ("offset", songs.Count.ToString())]);
                var page = (rs.SongsByGenre?.Song ?? []).Select(s => new Song(s, server)).ToList();
                songs.AddRange(page);
                if (page.Count < pageSize)
                {
                    return songs;
                }
            }
        }

        /// <summary>Random songs, optionally only from some years. Not every server respects the years.</summary>
        /// <param name="size">500 is the most a server gives at once.</param>
        public static async Task<List<Song>> GetRandomSongs(Server server, int size = 500, int? fromYear = null, int? toYear = null)
        {
            List<(string, string)> parameters = [("size", size.ToString())];
            if (fromYear != null)
            {
                parameters.Add(("fromYear", fromYear.Value.ToString()));
            }
            if (toYear != null)
            {
                parameters.Add(("toYear", toYear.Value.ToString()));
            }
            var rs = await Execute<GetRandomSongsSuccessResponse>(server, "/rest/getRandomSongs", parameters);
            return [.. (rs.RandomSongs?.Song ?? []).Select(s => new Song(s, server))];
        }

        public static async Task<List<Playlist>> GetPlaylists(Server server)
        {
            var rs = await Execute<GetPlaylistsSuccessResponse>(server, "/rest/getPlaylists", []);
            return [.. rs.Playlists?.Playlist ?? []];
        }

        public static async Task<DetailedPlaylist> GetPlaylist(Server server, string id)
        {
            var rs = await Execute<GetPlaylistSuccessResponse>(server, "/rest/getPlaylist", [("id", id)]);

            if (rs.Playlist != null)
            {
                var playlist = rs.Playlist;
                List<Song> songs = [];
                foreach (var song in playlist.Entry ?? [])
                {
                    songs.Add(new Song(song, server));
                }
                return new DetailedPlaylist(server, playlist.Id, playlist.Name, playlist.Comment ?? "", playlist.Owner ?? "", playlist.Public ?? false, songs);
            }
            else
            {
                throw new ArgumentException($"Playlist with id '{id}' was not found.");
            }
        }

        public static async Task<Playlist?> CreatePlaylist(Server server, string name, List<string> songIds)
        {
            return (await Execute<CreatePlaylistSuccessResponse>(server, "/rest/createPlaylist", [("name", name), .. songIds.Select(s => ("songId", s))])).Playlist;
        }

        public static async Task UpdatePlaylist(DetailedPlaylist playlist)
        {
            DetailedPlaylist currPlaylist = await GetPlaylist(playlist.Server, playlist.Id);
            List<string> songIndices = [];
            for (int i = currPlaylist.Songs.Count - 1; i >= 0; i--)
            {
                songIndices.Add(i.ToString());
            }
            await UpdatePlaylist(playlist.Server, playlist.Id, playlist.Name, playlist.Description, playlist.IsPublic, songIndices, [.. playlist.Songs.Select(s => s.Id)]);
        }

        public static async Task UpdatePlaylist(Server server, string playlistId, string? name, string? comment, bool? isPublic, List<string> songIndicesToRemove, List<string> songIdsToAdd)
        {
            List<(string, string)> parameters = [];
            if (name != null)
            {
                parameters.Add(("name", name));
            }
            if (comment != null)
            {
                parameters.Add(("comment", comment));
            }
            if (isPublic != null)
            {
                parameters.Add(("public", ((bool)isPublic ? "true" : "false")));
            }
            parameters.AddRange([.. songIndicesToRemove.Select(index => ("songIndexToRemove", index))]);
            parameters.AddRange([.. songIdsToAdd.Select(index => ("songIdToAdd", index))]);
            await ExecuteLongUrl(server, "/rest/updatePlaylist", [("playlistId", playlistId)], parameters);
        }

        public static async Task DeletePlaylist(Server server, string id)
        {
            await Execute<SubsonicSuccessResponse>(server, "/rest/deletePlaylist", [("id", id)]);
        }

        /// <summary>The extension for telling the current song by its place in the queue, which can hold the same song twice.</summary>
        private const string IndexBasedQueue = "indexBasedQueue";

        /// <summary>The queue that was last saved for the user, by any app; null if there is none.</summary>
        public static async Task<ServerPlayQueue?> GetPlayQueue(Server server)
        {
            try
            {
                if ((await server.GetExtensions()).Supports(IndexBasedQueue))
                {
                    var queue = (await Execute<GetPlayQueueByIndexSuccessResponse>(server, "/rest/getPlayQueueByIndex", [])).PlayQueueByIndex;
                    return Create(queue?.Entry, _ => queue?.CurrentIndex ?? 0, queue?.Position, queue?.Changed);
                }
                var classic = (await Execute<GetPlayQueueSuccessResponse>(server, "/rest/getPlayQueue", [])).PlayQueue;
                return Create(classic?.Entry, songs => songs.FindIndex(s => s.Id == classic?.Current), classic?.Position, classic?.Changed);
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                return null;
            }

            ServerPlayQueue? Create(ICollection<Child>? entries, Func<List<Song>, int> findCurrent, int? position, DateTimeOffset? changed)
            {
                List<Song> songs = [.. (entries ?? []).Select(s => new Song(s, server))];
                if (songs.Count == 0)
                {
                    return null;
                }
                int current = findCurrent(songs);
                // The position belongs to the current song, so without that song it means nothing.
                return current >= 0 && current < songs.Count
                    ? new(new(songs, current, TimeSpan.FromMilliseconds(Math.Max(0, position ?? 0))), changed ?? default)
                    : new(new(songs, 0, TimeSpan.Zero), changed ?? default);
            }
        }

        /// <summary>
        /// Saves the queue for the user, for this or another app to continue. An empty one removes the saved queue.
        /// All songs have to be from <paramref name="server"/>. A long queue needs a server that takes forms (formPost).
        /// </summary>
        public static async Task SavePlayQueue(Server server, PlayQueueState queue)
        {
            bool byIndex = (await server.GetExtensions()).Supports(IndexBasedQueue);
            List<(string, string)> parameters = [.. queue.Songs.Select(s => ("id", s.Id))];
            if (queue.Songs.Count > 0)
            {
                int current = Math.Clamp(queue.CurrentIndex, 0, queue.Songs.Count - 1);
                parameters.Add(byIndex ? ("currentIndex", current.ToString()) : ("current", queue.Songs[current].Id));
                parameters.Add(("position", ((long)Math.Max(0, queue.Position.TotalMilliseconds)).ToString()));
            }
            await Execute<SubsonicSuccessResponse>(server, byIndex ? "/rest/savePlayQueueByIndex" : "/rest/savePlayQueue", parameters);
        }

        /// <summary>The server's internet radio stations; empty for a server without internet radio.</summary>
        public static async Task<List<RadioStation>> GetRadioStations(Server server)
        {
            try
            {
                var rs = await Execute<GetInternetRadioStationsSuccessResponse>(server, "/rest/getInternetRadioStations", []);
                return [.. (rs.InternetRadioStations?.InternetRadioStation ?? []).Select(s => new RadioStation(s, server))];
            }
            catch (HttpRequestException ex) when (IsMissing(ex))
            {
                return [];
            }
        }

        /// <summary>
        /// Whether to offer adding, changing and deleting stations: false only when the server says that the user isn't
        /// an administrator. A server that doesn't say, or can't be asked, is left to refuse the change itself.
        /// </summary>
        public static async Task<bool> MayManageRadio(Server server)
        {
            return (await GetRoles(server))?.AdminRole != false;
        }

        /// <summary>What the user may do; null if the server can't say.</summary>
        internal static async Task<UserRoles?> GetRoles(Server server)
        {
            if (server.Username.Length == 0)
            {
                return null;
            }
            try
            {
                return (await Execute<UserRolesResponse>(server, "/rest/getUser", [("username", server.Username)])).User;
            }
            catch (Exception ex) when (ex is SubsonicApiException or HttpRequestException or IllegalResponseException or TaskCanceledException)
            {
                return null;
            }
        }

        /// <summary>Adds a station. Servers usually only let administrators do this (error 50).</summary>
        public static async Task CreateRadioStation(Server server, string name, string streamUrl, string homePageUrl = "")
        {
            List<(string, string)> parameters = [("streamUrl", streamUrl), ("name", name)];
            if (homePageUrl.Length > 0)
            {
                parameters.Add(("homepageUrl", homePageUrl));
            }
            await Execute<SubsonicSuccessResponse>(server, "/rest/createInternetRadioStation", parameters);
        }

        /// <param name="homePageUrl">"" removes the home page.</param>
        public static async Task UpdateRadioStation(RadioStation station, string name, string streamUrl, string homePageUrl)
        {
            await Execute<SubsonicSuccessResponse>(station.Server, "/rest/updateInternetRadioStation",
                [("id", station.Id), ("streamUrl", streamUrl), ("name", name), ("homepageUrl", homePageUrl)]);
        }

        public static async Task DeleteRadioStation(RadioStation station)
        {
            await Execute<SubsonicSuccessResponse>(station.Server, "/rest/deleteInternetRadioStation", [("id", station.Id)]);
        }

        /// <summary>The links the user may manage; empty for a server without sharing.</summary>
        public static async Task<List<SharedLink>> GetShares(Server server)
        {
            try
            {
                var rs = await Execute<GetSharesSuccessResponse>(server, "/rest/getShares", []);
                return [.. (rs.Shares?.Share ?? []).Select(s => new SharedLink(s, server))];
            }
            catch (HttpRequestException ex) when (IsMissing(ex))
            {
                return [];
            }
        }

        /// <summary>Whether the server doesn't have what was asked of it, e.g. sharing.</summary>
        public static bool IsMissing(HttpRequestException ex) =>
            ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.NotImplemented;

        /// <summary>
        /// Makes a public link to songs or an album. Users need the server's permission (error 50). Many songs need a
        /// server that takes forms (formPost).
        /// </summary>
        /// <param name="ids">Songs in the order to share them in, or an album. The API promises no other kinds.</param>
        /// <param name="expires">Null for never, though the server may then choose a date itself: see the result.</param>
        /// <returns>The new link, or null if the server made one but didn't say which.</returns>
        public static async Task<SharedLink?> CreateShare(Server server, IEnumerable<string> ids, string description, DateTimeOffset? expires)
        {
            List<(string, string)> parameters = [.. ids.Select(id => ("id", id))];
            if (description.Length > 0)
            {
                parameters.Add(("description", description));
            }
            if (expires is DateTimeOffset date)
            {
                parameters.Add(("expires", date.ToUnixTimeMilliseconds().ToString()));
            }
            var rs = await Execute<CreateSharesSuccessResponse>(server, "/rest/createShare", parameters);
            return rs.Shares?.Share?.FirstOrDefault() is Share share ? new SharedLink(share, server) : null;
        }

        /// <summary>Changes a link. Both values are always sent, as a server may reset one that is left out.</summary>
        /// <param name="description">"" removes it.</param>
        /// <param name="expires">Null for never.</param>
        public static async Task UpdateShare(SharedLink link, string description, DateTimeOffset? expires)
        {
            await Execute<SubsonicSuccessResponse>(link.Server, "/rest/updateShare",
                [("id", link.Id), ("description", description), ("expires", (expires?.ToUnixTimeMilliseconds() ?? 0).ToString())]);
        }

        public static async Task DeleteShare(SharedLink link)
        {
            await Execute<SubsonicSuccessResponse>(link.Server, "/rest/deleteShare", [("id", link.Id)]);
        }

        /// <summary>The songs a link shares. Those of a shared album are asked for, as servers may list just the album.</summary>
        public static async Task<List<Song>> GetSongs(SharedLink link)
        {
            List<Song> songs = [];
            foreach (var entry in link.Entries)
            {
                if (entry.IsDir)
                {
                    songs.AddRange(((await GetAlbum(link.Server, entry.Id)).Song ?? []).Select(s => new Song(s, link.Server)));
                }
                else if (entry.IsVideo != true)
                {
                    songs.Add(new Song(entry, link.Server));
                }
            }
            return songs;
        }

        private static Task<T> Execute<T>(Server server, string baseUrl, List<(string, string)> parameters) where T : SubsonicSuccessResponse
        {
            return PostOrGet(server, ToRelativePath(baseUrl), parameters, () =>
            {
                var urls = GetUrls(ToRelativePath(baseUrl), server.GetParameters(), parameters);
                if (urls.Count > 1)
                {
                    throw new ArgumentException($"The request is too long for this server: its URL would be over {URL_LIMIT} characters.");
                }
                return Get<T>(server, urls[0]);
            });
        }

        /// <summary>For requests whose optional parameters can be spread over several requests if they don't fit in one URL.</summary>
        private static Task ExecuteLongUrl(Server server, string baseUrl, List<(string, string)> requiredParameters,
                                           List<(string, string)> optionalParameters)
        {
            return PostOrGet(server, ToRelativePath(baseUrl), [.. requiredParameters, .. optionalParameters], async () =>
            {
                SubsonicSuccessResponse? response = null;
                // One after the other: when removing songs from a playlist, the positions depend on the previous request.
                foreach (string url in GetUrls(ToRelativePath(baseUrl), [.. requiredParameters, .. server.GetParameters()], optionalParameters))
                {
                    response = await Get<SubsonicSuccessResponse>(server, url);
                }
                return response!;
            });
        }

        /// <summary>
        /// Sends a request as a form (POST) if the server supports it: the login then stays out of URLs, which servers
        /// and proxies write to their logs, and there is no length limit. Otherwise uses <paramref name="get"/>.
        /// </summary>
        private static async Task<T> PostOrGet<T>(Server server, string path, List<(string, string)> parameters, Func<Task<T>> get)
            where T : SubsonicSuccessResponse
        {
            var extensions = await server.GetExtensions();
            if (extensions.ConnectionError != null)
            {
                // Don't make the user wait for a second timeout.
                ExceptionDispatchInfo.Throw(extensions.ConnectionError);
            }
            if (server.RejectsPost || !extensions.Supports("formPost"))
            {
                return await get();
            }
            try
            {
                List<(string, string)> all = [.. server.GetParameters(), .. parameters];
                return await ApiLog.Call($"POST {path}?{string.Join('&', all.Select(GetParameterString))}",
                    () => server.Client.PostAsync(path, new FormUrlEncodedContent(all.Select(p => KeyValuePair.Create(p.Item1, p.Item2)))),
                    SubsonicJson.ReadResponse<T>);
            }
            catch (Exception ex) when (ex is SubsonicApiException { Code: MissingParameter }
                || ex is HttpRequestException { StatusCode: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError })
            {
                // Something in between, like a proxy that blocks POST or a redirect that drops the form, got in the way.
                // The server didn't act on the request, so it can be repeated.
                T response = await get();
                server.RejectsPost = true;
                return response;
            }
        }

        private static Task<T> Get<T>(Server server, string url) where T : SubsonicSuccessResponse
        {
            return ApiLog.Call($"GET {url}", () => server.Client.GetAsync(url), SubsonicJson.ReadResponse<T>);
        }

        private static List<string> GetUrls(string baseUrl, List<(string, string)> requiredParameters, List<(string, string)> optionalParameters)
        {
            string baseUrlWithRequiredParams = $"{baseUrl}?";
            foreach (var parameter in requiredParameters)
            {
                baseUrlWithRequiredParams += GetParameterString(parameter) + "&";
            }
            baseUrlWithRequiredParams = baseUrlWithRequiredParams[..baseUrlWithRequiredParams.LastIndexOf('&')];

            List<string> urls = [];
            string currentUrl = $"{baseUrlWithRequiredParams}";
            foreach (var parameter in optionalParameters)
            {
                string newUrl = $"{currentUrl}&{GetParameterString(parameter)}";
                if (newUrl.Length >= URL_LIMIT)
                {
                    urls.Add(currentUrl);
                    currentUrl = $"{baseUrlWithRequiredParams}&{GetParameterString(parameter)}";
                }
                else
                {
                    currentUrl = newUrl;
                }
            }
            urls.Add(currentUrl);
            return urls;
        }

        internal static string GetParameterString((string, string) parameter)
        {
            return $"{Uri.EscapeDataString(parameter.Item1)}={Uri.EscapeDataString(parameter.Item2 ?? "")}";
        }

        /// <summary>
        /// "/rest/ping" would resolve against the host root and drop a subpath such as /navidrome;
        /// "rest/ping" resolves against the server address.
        /// </summary>
        private static string ToRelativePath(string path) => path.TrimStart('/');

        public enum AlbumListType
        {
            random, newest, highest, frequent, recent, alphabeticalByName, alphabeticalByArtist, starred, byYear, byGenre
        }

        public enum StarType
        {
            Song, Album, Artist
        }
    }
}
