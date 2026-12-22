using System;
using System.Collections.Generic;
using System.Text.Json;
using Windows.Storage;
using WinSonic.Model;
using WinSonic.Model.Settings;

namespace WinSonic.Persistence
{
    internal class RoamingSettings
    {
        private readonly ApplicationDataContainer roaming;

        public PlayerSettingGroup PlayerSettings { get; private set; }

        public AlbumSettingGroup AlbumSettings { get; private set; }

        public GenreSettingGroup GenreSettings { get; private set; }

        public BehaviorSettingGroup BehaviorSettings { get; private set; }

        public LoggingSettingGroup LoggingSettings { get; private set; }

        public StorageSettingGroup StorageSettings { get; private set; }

        public ServerSettingGroup ServerSettings { get; private set; }

        public RoamingSettings() : this(ApplicationData.Current.RoamingSettings, new PasswordVaultCredentialStore())
        {
        }

        /// <param name="container">Where settings are kept.</param>
        /// <param name="credentialStore">Where server secrets are kept; null keeps them in <paramref name="container"/>.</param>
        public RoamingSettings(ApplicationDataContainer container, ICredentialStore? credentialStore)
        {
            roaming = container;
            PlayerSettings = CreateSettings<PlayerSettingGroup, Dictionary<string, string>>();
            AlbumSettings = CreateSettings<AlbumSettingGroup, Dictionary<string, string>>();
            GenreSettings = CreateSettings<GenreSettingGroup, Dictionary<string, string>>();
            BehaviorSettings = CreateSettings<BehaviorSettingGroup, Dictionary<string, string>>();
            LoggingSettings = CreateSettings<LoggingSettingGroup, Dictionary<string, string>>();
            StorageSettings = CreateSettings<StorageSettingGroup, Dictionary<string, string>>();
            ServerSettings = CreateSettings<ServerSettingGroup, List<Dictionary<string, string>>>(
                s => s.CredentialStore = credentialStore);
            if (ServerSettings.NeedsSave)
            {
                // Moves secrets saved by older versions into Credential Locker. If that fails, they stay
                // in the settings and the app keeps working; the move is tried again on the next start.
                try
                {
                    SaveSetting(ServerSettings);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Could not migrate server credentials: {ex}");
                }
            }
        }

        public T CreateSettings<T, U>(Action<T>? configure = null)
            where U : class, new()
            where T : ISettingGroup<U>, new()
        {
            if (Activator.CreateInstance(typeof(T)) is not T setting)
            {
                throw new NullReferenceException($"Could not create type: {typeof(T)}");
            }
            configure?.Invoke(setting);
            if (roaming.Values[setting.Key] is string json)
            {
                U? config = JsonSerializer.Deserialize<U>(json);
                if (config != null)
                {
                    setting.Load(config);
                }
            }
            return setting;
        }

        public void SaveSetting<T>(ISettingGroup<T> setting) where T : class, new()
        {
            string json = JsonSerializer.Serialize(setting.ToData());
            roaming.Values[setting.Key] = json;
            setting.OnSave();
        }
    }
}
