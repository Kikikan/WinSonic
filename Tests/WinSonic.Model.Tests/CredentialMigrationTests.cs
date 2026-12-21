using System.Security.Cryptography;
using System.Text;
using FakeSubsonic;
using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;

namespace WinSonic.Model.Tests;

/// <summary>
/// Users upgrading from versions that kept a token and salt in the settings must keep their servers,
/// and the secret must end up in the credential store without ever being lost.
/// </summary>
public class CredentialMigrationTests
{
    private const string LegacySalt = "abcdef0123456789";

    /// <summary>Settings exactly as versions before the credential store saved them.</summary>
    private static List<Dictionary<string, string>> LegacySettings(FakeSubsonicServer fake) =>
    [
        new()
        {
            ["name"] = "Home",
            ["address"] = fake.Address + "/",
            ["username"] = fake.Username,
            ["password"] = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(fake.Password + LegacySalt))).ToLowerInvariant(),
            ["salt"] = LegacySalt,
            ["enabled"] = "True",
        }
    ];

    private static ServerSettingGroup Load(List<Dictionary<string, string>> data, ICredentialStore store)
    {
        var group = new ServerSettingGroup { CredentialStore = store };
        group.Load(data);
        return group;
    }

    private static List<Dictionary<string, string>> Save(ServerSettingGroup group) =>
        ((ISettingGroup<List<Dictionary<string, string>>>)group).ToData();

    [Fact]
    public async Task Upgrading_keeps_the_server_working_and_moves_the_secret_to_the_store()
    {
        using var fake = new FakeSubsonicServer();
        var store = new MemoryStore();

        var firstLaunch = Load(LegacySettings(fake), store);
        await SubsonicApiHelper.Ping(firstLaunch.Servers[0]);
        Assert.True(firstLaunch.NeedsSave);
        var saved = Save(firstLaunch);

        Assert.DoesNotContain(saved[0].Keys, k => k is "password" or "salt" or "secret");
        var secondLaunch = Load(saved, store);
        Assert.False(secondLaunch.NeedsSave);
        await SubsonicApiHelper.Ping(secondLaunch.Servers[0]);
    }

    [Fact]
    public async Task When_the_store_fails_the_secret_stays_in_the_settings_and_migration_is_retried()
    {
        using var fake = new FakeSubsonicServer();
        var broken = new MemoryStore { Broken = true };

        var saved = Save(Load(LegacySettings(fake), broken));
        var nextLaunch = Load(saved, broken);
        await SubsonicApiHelper.Ping(nextLaunch.Servers[0]);
        Assert.True(nextLaunch.NeedsSave);

        // Once the store works again, the secret moves there and leaves the settings.
        var working = new MemoryStore();
        var migrated = Save(Load(saved, working));
        Assert.DoesNotContain("secret", migrated[0].Keys);
        await SubsonicApiHelper.Ping(Load(migrated, working).Servers[0]);
    }

    [Fact]
    public void Removing_a_server_deletes_its_secret()
    {
        var store = new MemoryStore();
        var group = new ServerSettingGroup { CredentialStore = store };
        var server = new Server("Home", "https://music.example.com", "me", "secret");
        group.AddServer(server);
        Save(group);
        Assert.NotNull(store.Read(server.CredentialKey));

        group.RemoveServer(server);

        Assert.Null(store.Read(server.CredentialKey));
    }

    [Fact]
    public void Changing_another_setting_leaves_the_store_alone()
    {
        // Credential Locker is slow enough that writing to it on every change of the streaming quality was felt.
        var store = new MemoryStore();
        var group = new ServerSettingGroup { CredentialStore = store };
        group.AddServer(new Server("Home", "https://music.example.com", "me", "secret"));
        var nextLaunch = Load(Save(group), store);
        int accesses = store.Accesses;

        nextLaunch.Servers[0].MaxBitRate = 128;
        var saved = Save(nextLaunch);

        Assert.Equal(accesses, store.Accesses);
        Assert.DoesNotContain("secret", saved[0].Keys);
    }

    internal sealed class MemoryStore : ICredentialStore
    {
        private readonly Dictionary<string, string> _secrets = [];
        public bool Broken { get; init; }

        /// <summary>How often a secret was read or written.</summary>
        public int Accesses { get; private set; }

        public string? Read(string key)
        {
            Accesses++;
            return Broken ? null : _secrets.GetValueOrDefault(key);
        }

        public bool Write(string key, string secret)
        {
            Accesses++;
            if (Broken)
            {
                return false;
            }
            _secrets[key] = secret;
            return true;
        }

        public void Delete(string key) => _secrets.Remove(key);
    }
}
