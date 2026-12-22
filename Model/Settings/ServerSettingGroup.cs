using System.Collections.Immutable;
using WinSonic.Model.Api;

namespace WinSonic.Model.Settings
{
    public class ServerSettingGroup : ISettingGroup<List<Dictionary<string, string>>>
    {
        private readonly List<Server> _servers = [];
        public string Key => "servers";
        public ImmutableList<Server> ActiveServers { get { return _servers.Where(s => s.Enabled).ToImmutableList(); } }
        public ImmutableList<Server> Servers { get => _servers.ToImmutableList(); }

        /// <summary>Where server secrets are kept. When null, they are stored with the other settings.</summary>
        public ICredentialStore? CredentialStore { get; set; }

        // Secrets known to be in the store. Writing one and reading it back takes long enough to be felt, so saving
        // other settings, such as a server's streaming quality, leaves the store alone.
        private readonly Dictionary<string, string> _storedSecrets = [];

        /// <summary>True when the loaded settings still contain secrets and should be saved again to move them out.</summary>
        public bool NeedsSave { get; private set; }

        public delegate void ServerHandler(Server server, ServerOperation operation);
        public event ServerHandler? ServerChanged;
        /// <summary>A server's connection was edited: the first one became the second. Raised before <see cref="ServerChanged"/>.</summary>
        public event Action<Server, Server>? ServerReplaced;

        public void Load(List<Dictionary<string, string>> settings)
        {
            foreach (var config in settings)
            {
                string key = $"{config["username"]}@{config["address"].Trim().TrimEnd('/')}";
                // Prefer the credential store; fall back to a secret kept in the settings (written when the store
                // failed), and finally to the token and salt that versions before the credential store saved.
                string? secret = CredentialStore?.Read(key);
                if (secret != null)
                {
                    _storedSecrets[key] = secret;
                }
                secret ??= config.GetValueOrDefault("secret");
                if (CredentialStore != null && (config.ContainsKey("password") || config.ContainsKey("secret")))
                {
                    // The secret is still in the settings: save again to move it to the credential store.
                    NeedsSave = true;
                }
                _servers.Add(new(config, secret));
            }
        }

        List<Dictionary<string, string>> ISettingGroup<List<Dictionary<string, string>>>.ToData()
        {
            NeedsSave = false;
            return [.. _servers.Select(server =>
            {
                var data = server.ToDictionary();
                string secret = server.SerializeCredentials();
                // Only leave the secret out of the settings once the store has it, so a failure never loses it.
                bool stored = CredentialStore != null
                    && (_storedSecrets.GetValueOrDefault(server.CredentialKey) == secret
                        || (CredentialStore.Write(server.CredentialKey, secret)
                            && CredentialStore.Read(server.CredentialKey) == secret));
                if (stored)
                {
                    _storedSecrets[server.CredentialKey] = secret;
                }
                else
                {
                    data["secret"] = secret;
                    NeedsSave = CredentialStore != null;
                }
                return data;
            })];
        }

        public async Task<List<Server>> InitializeServers()
        {
            List<Server> disabledServers = [];
            if (_servers.Count > 0)
            {
                foreach (var server in _servers)
                {
                    if (server.Enabled)
                    {
                        try
                        {
                            await SubsonicApiHelper.Ping(server);
                        }
                        catch (Exception)
                        {
                            server.Enabled = false;
                            disabledServers.Add(server);
                        }
                    }
                }
            }
            return disabledServers;
        }

        public bool AddServer(Server server)
        {
            bool found = _servers
                .Where(s => s.Address == server.Address)
                .Where(s => s.Username == server.Username)
                .Any();

            if (found)
            {
                return false;
            }
            _servers.Add(server);
            ServerChanged?.Invoke(server, ServerOperation.ADDED);
            return true;
        }

        public bool ReplaceServer(Server oldServer, Server newServer)
        {
            int index = _servers.IndexOf(oldServer);
            if (index == -1)
            {
                return false;
            }
            // Editing the connection keeps the qualities.
            newServer.MaxBitRate = oldServer.MaxBitRate;
            newServer.DownloadMaxBitRate = oldServer.DownloadMaxBitRate;
            _servers.RemoveAt(index);
            _servers.Insert(index, newServer);
            DeleteSecret(oldServer);
            ServerReplaced?.Invoke(oldServer, newServer);
            ServerChanged?.Invoke(oldServer, ServerOperation.REMOVED);
            ServerChanged?.Invoke(newServer, ServerOperation.ADDED);
            return true;
        }

        public void RemoveServer(Server server)
        {
            _servers.Remove(server);
            DeleteSecret(server);
            ServerChanged?.Invoke(server, ServerOperation.REMOVED);
        }

        private void DeleteSecret(Server server)
        {
            _storedSecrets.Remove(server.CredentialKey);
            CredentialStore?.Delete(server.CredentialKey);
        }

        public static async Task<List<Server>> TryPing(List<Server> servers)
        {
            List<Server> unsuccessfulServers = [];
            foreach (var server in servers)
            {
                try
                {
                    await SubsonicApiHelper.Ping(server);
                    server.Enabled = true;
                }
                catch (Exception)
                {
                    unsuccessfulServers.Add(server);
                }
            }
            return unsuccessfulServers;
        }

        public void ToggledServer(Server server, bool value)
        {
            ServerChanged?.Invoke(server, value ? ServerOperation.ENABLED : ServerOperation.DISABLED);
        }

        public enum ServerOperation
        {
            ADDED,
            REMOVED,
            ENABLED,
            DISABLED
        }
    }
}
