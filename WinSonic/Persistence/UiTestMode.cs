using System;
using System.Linq;
using Windows.Storage;
using WinSonic.Model;

namespace WinSonic.Persistence
{
    /// <summary>
    /// Started with --ui-test-server=&lt;address&gt; by the UI tests. The app then uses a fresh settings container
    /// and only the given test server, so a test run never reads or changes the user's own servers,
    /// saved credentials or settings.
    /// </summary>
    internal static class UiTestMode
    {
        private const string Flag = "--ui-test-server=";
        private const string ContainerName = "UiTest";

        public static string? ServerAddress { get; } = Environment.GetCommandLineArgs()
            .FirstOrDefault(arg => arg.StartsWith(Flag, StringComparison.Ordinal))?[Flag.Length..];

        public static bool IsActive => ServerAddress != null;

        /// <summary>An empty folder for the files of a test run.</summary>
        public static string CreateFolder()
        {
            string folder = System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, ContainerName);
            if (System.IO.Directory.Exists(folder))
            {
                System.IO.Directory.Delete(folder, recursive: true);
            }
            return System.IO.Directory.CreateDirectory(folder).FullName;
        }

        public static RoamingSettings CreateSettings()
        {
            var local = ApplicationData.Current.LocalSettings;
            local.DeleteContainer(ContainerName);
            var container = local.CreateContainer(ContainerName, ApplicationDataCreateDisposition.Always);
            // No credential store: the test password stays in the test container, never in Credential Locker.
            var settings = new RoamingSettings(container, credentialStore: null);
            // Same credentials as the fake server's defaults (Tests/FakeSubsonic).
            settings.ServerSettings.AddServer(new Server("UI test server", ServerAddress!, "test", "test"));
            // Off, so tests see every stream the player asks for; a test of the cache turns it on.
            settings.StorageSettings.CacheLimitMb = 0;
            return settings;
        }
    }
}
