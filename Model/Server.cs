using System.Security.Cryptography;
using System.Text;
using WinSonic.Model.Api;

namespace WinSonic.Model
{
    public class Server
    {
        internal HttpClient Client { get; } = new HttpClient();
        public string Name { get; private set; }
        /// <summary>Server URL without a trailing slash, e.g. https://example.com/navidrome</summary>
        public string Address { get; private set; }
        /// <summary>The account. With an API key, it is only known once <see cref="SubsonicApiHelper.SignIn"/> asked the server.</summary>
        public string Username { get; private set; }
        public bool Enabled { get; set; } = true;
        /// <summary>The server converts songs above this bitrate (kbps) before sending them; 0 streams the original files.</summary>
        public int MaxBitRate { get; set; }
        /// <summary>Like <see cref="MaxBitRate"/>, for songs downloaded to the device.</summary>
        public int DownloadMaxBitRate { get; set; }
        public string Description => $"{Address} ({Username}{(UsesApiKey ? ", API key" : "")})";
        /// <summary>Identifies this server's secret in the credential store.</summary>
        public string CredentialKey => $"{Username}@{Address}";

        // An API key, or else the password (a fresh salt can be used per request),
        // or else only a token and salt saved by an older version of the app.
        private readonly string? _apiKey;
        private readonly string? _password;
        private readonly string? _legacyToken;
        private readonly string? _legacySalt;

        // Media URLs (streams, cover art) use one salt per session so their URLs stay stable and cacheable.
        private readonly (string Token, string Salt) _sessionAuth;

        public Server(string name, string uri, string username, string password)
        {
            Name = name;
            Address = NormalizeAddress(uri);
            Username = username;
            _password = password;
            _sessionAuth = CreateAuth();
            InitClient();
        }

        /// <summary>A server that is signed in to with an API key (the OpenSubsonic apiKeyAuthentication extension) instead of a password.</summary>
        public static Server WithApiKey(string name, string uri, string apiKey) => new(name, uri, apiKey);

        private Server(string name, string uri, string apiKey)
        {
            Name = name;
            Address = NormalizeAddress(uri);
            Username = "";
            _apiKey = apiKey.Trim();
            _sessionAuth = CreateAuth();
            InitClient();
        }

        /// <summary>Creates a server with new connection details that keeps the credentials of <paramref name="credentialsFrom"/>.</summary>
        public Server(string name, string uri, string username, Server credentialsFrom)
        {
            Name = name;
            Address = NormalizeAddress(uri);
            Username = credentialsFrom.UsesApiKey ? credentialsFrom.Username : username;
            _apiKey = credentialsFrom._apiKey;
            _password = credentialsFrom._password;
            _legacyToken = credentialsFrom._legacyToken;
            _legacySalt = credentialsFrom._legacySalt;
            _sessionAuth = CreateAuth();
            InitClient();
        }

        /// <param name="data">Settings saved by <see cref="ToDictionary"/>.</param>
        /// <param name="secret">The value from <see cref="SerializeCredentials"/>, or null to use the token
        /// and salt stored in <paramref name="data"/> by older versions.</param>
        public Server(Dictionary<string, string> data, string? secret)
        {
            Name = data["name"];
            Address = NormalizeAddress(data["address"]);
            Username = data["username"];
            Enabled = !data.TryGetValue("enabled", out var enabled) || bool.Parse(enabled);
            MaxBitRate = ReadBitRate(data, "maxBitRate");
            DownloadMaxBitRate = ReadBitRate(data, "downloadMaxBitRate");
            if (secret != null && secret.StartsWith("k:"))
            {
                _apiKey = secret[2..];
            }
            else if (secret != null && secret.StartsWith("p:"))
            {
                _password = secret[2..];
            }
            else if (secret != null && secret.StartsWith("t:") && secret.IndexOf(':', 2) is int split && split > 0)
            {
                _legacyToken = secret[2..split];
                _legacySalt = secret[(split + 1)..];
            }
            else
            {
                _legacyToken = data.GetValueOrDefault("password");
                _legacySalt = data.GetValueOrDefault("salt");
            }
            _sessionAuth = CreateAuth();
            InitClient();
        }

        private static int ReadBitRate(Dictionary<string, string> data, string name) =>
            data.TryGetValue(name, out var limit) && int.TryParse(limit, out int kbps) && kbps > 0 ? kbps : 0;

        /// <summary>Signs in with an API key rather than a username and password.</summary>
        public bool UsesApiKey => _apiKey != null;

        /// <summary>Sets the account an API key belongs to, as the server reported it.</summary>
        internal void SetUsername(string username) => Username = username;

        /// <summary>Forms (POST) don't get through to this server although it supports them, e.g. because of a proxy.</summary>
        internal bool RejectsPost { get; set; }

        private readonly object _extensionsLock = new();
        private Task<ServerExtensions>? _extensions;

        /// <summary>
        /// The OpenSubsonic extensions this server supports, for deciding whether a feature can be used.
        /// The server is asked once; never throws. While it can't be reached, it counts as having none and is asked again next time.
        /// </summary>
        public Task<ServerExtensions> GetExtensions()
        {
            lock (_extensionsLock)
            {
                if (_extensions == null || (_extensions.IsCompletedSuccessfully && _extensions.Result.Error != null))
                {
                    _extensions = SubsonicApiHelper.GetExtensions(this);
                }
                return _extensions;
            }
        }

        private readonly object _rolesLock = new();
        private Task<UserRoles?>? _roles;

        /// <summary>
        /// Whether to offer sharing: false only when the server says that the user may not. A server that doesn't say, or
        /// can't be asked, is left to refuse it itself. The answer is remembered; never throws.
        /// </summary>
        /// <param name="askAgain">Forget the remembered answer.</param>
        public async Task<bool> MayShare(bool askAgain = false)
        {
            Task<UserRoles?> roles;
            lock (_rolesLock)
            {
                if (_roles == null || (_roles.IsCompleted && (askAgain || !_roles.IsCompletedSuccessfully || _roles.Result == null)))
                {
                    _roles = SubsonicApiHelper.GetRoles(this);
                }
                roles = _roles;
            }
            return (await roles)?.ShareRole != false;
        }

        private void InitClient()
        {
            // The trailing slash makes relative request paths keep any subpath, e.g. https://host/navidrome/rest/ping.
            Client.BaseAddress = new Uri(Address + "/");
            Client.Timeout = TimeSpan.FromSeconds(10);
        }

        private static string NormalizeAddress(string uri) => uri.Trim().TrimEnd('/');

        /// <summary>Settings to persist. Contains no secrets: those go through <see cref="SerializeCredentials"/>.</summary>
        public Dictionary<string, string> ToDictionary()
        {
            return new Dictionary<string, string>
            {
                ["name"] = Name,
                ["address"] = Address,
                ["username"] = Username,
                ["enabled"] = Enabled.ToString(),
                ["maxBitRate"] = MaxBitRate.ToString(),
                ["downloadMaxBitRate"] = DownloadMaxBitRate.ToString()
            };
        }

        public string SerializeCredentials()
        {
            return _apiKey != null ? $"k:{_apiKey}"
                : _password != null ? $"p:{_password}"
                : $"t:{_legacyToken}:{_legacySalt}";
        }

        /// <summary>Parameters for the one request that works without logging in, getOpenSubsonicExtensions.</summary>
        internal static List<(string, string)> AnonymousParameters => [("c", "winsonic"), ("v", "1.16.1"), ("f", "json")];

        /// <summary>Parameters of every API request: authentication with a fresh salt, and JSON as the response format.</summary>
        public List<(string, string)> GetParameters()
        {
            var (token, salt) = CreateAuth();
            return [.. AuthParameters(token, salt), ("f", "json")];
        }

        /// <summary>A URL for an endpoint such as stream or getCoverArt, with authentication and escaped parameters.</summary>
        public Uri BuildUri(string endpoint, params (string, string?)[] parameters)
        {
            var all = AuthParameters(_sessionAuth.Token, _sessionAuth.Salt).Concat(parameters.Select(p => (p.Item1, p.Item2 ?? "")));
            return new Uri($"{Address}/rest/{endpoint}?{string.Join('&', all.Select(SubsonicApiHelper.GetParameterString))}");
        }

        private List<(string, string)> AuthParameters(string token, string salt)
        {
            if (_apiKey != null)
            {
                // The username must not be sent with a key: servers answer that with error 43.
                return [("c", "winsonic"), ("apiKey", _apiKey), ("v", "1.16.1")];
            }
            return [("c", "winsonic"), ("u", Username), ("t", token), ("s", salt), ("v", "1.16.1")];
        }

        private (string Token, string Salt) CreateAuth()
        {
            if (_apiKey != null)
            {
                return ("", "");
            }
            if (_password == null)
            {
                return (_legacyToken ?? "", _legacySalt ?? "");
            }
            string salt = GenerateRandomAlphanumericString(16);
            return (Md5Hex(_password + salt), salt);
        }

        private static string Md5Hex(string text)
        {
            return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }

        static string GenerateRandomAlphanumericString(int length)
        {
            const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            var result = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                result.Append(chars[RandomNumberGenerator.GetInt32(chars.Length)]);
            }
            return result.ToString();
        }
    }
}
