namespace WinSonic.Model.Api
{
    /// <summary>
    /// The OpenSubsonic extensions a server supports, i.e. which optional features can be used with it.
    /// See https://opensubsonic.github.io/docs/extensions/ for their names and versions.
    /// </summary>
    public sealed class ServerExtensions
    {
        /// <summary>For servers without any, such as classic Subsonic servers.</summary>
        public static ServerExtensions None { get; } = new([]);

        /// <summary>The server couldn't be asked.</summary>
        internal static ServerExtensions Unknown(Exception error) => new([]) { Error = error };

        /// <summary>Why the extensions aren't known, or null if they are.</summary>
        internal Exception? Error { get; private init; }

        /// <summary>Set if the server couldn't be reached at all (no answer), so other requests would fail as well.</summary>
        internal Exception? ConnectionError => Error is TaskCanceledException or HttpRequestException { StatusCode: null } ? Error : null;

        private readonly Dictionary<string, HashSet<int>> _versions;

        internal ServerExtensions(IEnumerable<OpenSubsonicExtension> extensions)
        {
            _versions = extensions
                .Where(e => e?.Name != null)
                .GroupBy(e => e.Name)
                .ToDictionary(g => g.Key, g => g.SelectMany(e => e.Versions ?? []).ToHashSet());
        }

        public IReadOnlyCollection<string> Names => _versions.Keys;

        /// <summary>False if the server couldn't be asked, so nothing can be said about what it supports.</summary>
        public bool IsKnown => Error == null;

        /// <summary>The optional features a user would notice, in words for them, and whether this server has each.</summary>
        public IReadOnlyList<(string Name, bool Supported)> Features =>
        [
            ("Synced lyrics", Supports("songLyrics") || Supports("songLyrics", 2)),
            ("Word-by-word lyrics", Supports("songLyrics", 2)),
            ("Opus streaming", Supports("transcoding")),
            ("Seeking in converted streams", Supports("transcoding") || Supports("transcodeOffset")),
            ("Sign-in with API key", Supports("apiKeyAuthentication")),
        ];

        /// <summary>Whether the server supports this version of an extension. Versions aren't compatible with each other.</summary>
        public bool Supports(string name, int version = 1) => _versions.TryGetValue(name, out var versions) && versions.Contains(version);
    }
}
