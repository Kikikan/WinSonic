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
        public string Username { get; private set; }
        public bool Enabled { get; set; } = true;
        public string Description => $"{Address} ({Username})";
        /// <summary>Identifies this server's secret in the credential store.</summary>
        public string CredentialKey => $"{Username}@{Address}";

        // Either the password is known (preferred: a fresh salt can be used per request),
        // or only a token and salt saved by an older version of the app.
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

        /// <summary>Creates a server with new connection details that keeps the credentials of <paramref name="credentialsFrom"/>.</summary>
        public Server(string name, string uri, string username, Server credentialsFrom)
        {
            Name = name;
            Address = NormalizeAddress(uri);
            Username = username;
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
            if (secret != null && secret.StartsWith("p:"))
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
                ["enabled"] = Enabled.ToString()
            };
        }

        public string SerializeCredentials()
        {
            return _password != null ? $"p:{_password}" : $"t:{_legacyToken}:{_legacySalt}";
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
            return [("c", "winsonic"), ("u", Username), ("t", token), ("s", salt), ("v", "1.16.1")];
        }

        private (string Token, string Salt) CreateAuth()
        {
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
