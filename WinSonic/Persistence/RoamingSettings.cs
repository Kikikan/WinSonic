using System;
using System.Collections.Generic;
using System.Text.Json;
using Windows.Storage;
using WinSonic.Model.Settings;

namespace WinSonic.Persistence
{
    internal class RoamingSettings
    {
        private readonly ApplicationDataContainer roaming = ApplicationData.Current.RoamingSettings;

        public PlayerSettingGroup PlayerSettings { get; private set; }

        public AlbumSettingGroup AlbumSettings { get; private set; }

        public BehaviorSettingGroup BehaviorSettings { get; private set; }

        public ServerSettingGroup ServerSettings { get; private set; }

        public RoamingSettings()
        {
            PlayerSettings = CreateSettings<PlayerSettingGroup, Dictionary<string, string>>();
            AlbumSettings = CreateSettings<AlbumSettingGroup, Dictionary<string, string>>();
            BehaviorSettings = CreateSettings<BehaviorSettingGroup, Dictionary<string, string>>();
            ServerSettings = CreateSettings<ServerSettingGroup, List<Dictionary<string, string>>>(
                s => s.CredentialStore = new PasswordVaultCredentialStore());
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
