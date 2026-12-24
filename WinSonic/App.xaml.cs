using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Media.Playback;
using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.Persistence;
using WinSonic.Player;
using WinSonic.ViewModels;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        internal RoamingSettings RoamingSettings { get; private set; } = UiTestMode.IsActive ? UiTestMode.CreateSettings() : new();

        public MainWindow? Window { get; private set; }
        /// <summary>The play queue and playback.</summary>
        public PlayerService Player { get; } = new();
        /// <summary>Remembers the queue between sessions.</summary>
        internal QueueKeeper QueueKeeper { get; }
        /// <summary>Downloaded songs and the cache of played ones.</summary>
        public SongStore Songs { get; }
        private readonly CacheKeeper cacheKeeper;

        public static new App Current => (App)Application.Current;

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            InitializeComponent();
            ApplyLogging();
            UnhandledException += App_UnhandledException;
            TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();
            Player.MediaPlayer.Volume = RoamingSettings.PlayerSettings.Volume;
            Player.ReplayGain = RoamingSettings.PlayerSettings.ReplayGain;
            Player.MediaPlayer.VolumeChanged += MediaPlayer_VolumeChanged;
            string folder = UiTestMode.IsActive ? UiTestMode.CreateFolder() : Windows.Storage.ApplicationData.Current.LocalFolder.Path;
            QueueKeeper = new(Player, RoamingSettings.ServerSettings, folder);
            Songs = CreateSongStore(System.IO.Path.Combine(folder, "Songs"));
            Player.UseFiles(Songs);
            cacheKeeper = new(Player, Songs);
        }

        private SongStore CreateSongStore(string folder)
        {
            var servers = RoamingSettings.ServerSettings;
            var songs = new SongStore(folder, () => servers.Servers) { CacheLimit = RoamingSettings.StorageSettings.CacheLimitBytes };
            servers.ServerReplaced += (from, to) => songs.MoveServer(from.CredentialKey, to.CredentialKey);
            servers.ServerChanged += (server, operation) =>
            {
                // An edited server is reported as removed, too, but it is still there.
                if (operation == Model.Settings.ServerSettingGroup.ServerOperation.REMOVED
                    && !servers.Servers.Exists(s => s.CredentialKey == server.CredentialKey))
                {
                    songs.RemoveServer(server.CredentialKey);
                }
            };
            songs.DownloadsFailed += (_, _) => Window?.DispatcherQueue.TryEnqueue(() =>
            {
                var status = songs.Status;
                if (status.Error != null)
                {
                    Window.ShowNotice($"{Count(status.Failed)} not downloaded. {DescribeError(status.Error)}", "Downloads");
                }
            });
            Ratings.Changed += (_, change) => songs.Apply(change);
            return songs;
        }

        /// <summary>Downloads songs and says so.</summary>
        /// <param name="collection">The album or playlist that the songs are.</param>
        public void Download(System.Collections.Generic.IReadOnlyList<Song> songs, SongCollection? collection = null)
        {
            if (songs.Count > 0)
            {
                Songs.Download(songs, collection);
                Window?.ShowNotice($"Downloading {Count(songs.Count)}. See the Downloads page for progress.", "Downloads", InfoBarSeverity.Informational);
            }
        }

        /// <summary>Shows a folder of the app in Explorer.</summary>
        public static async Task OpenFolder(string path)
        {
            System.IO.Directory.CreateDirectory(path); // There is none before the first song.
            await Windows.System.Launcher.LaunchFolderAsync(await Windows.Storage.StorageFolder.GetFolderFromPathAsync(path));
        }

        private static string Count(int songs) => songs == 1 ? "1 song" : $"{songs:N0} songs";

        /// <summary>Changes how much space played songs may take up, from now on and for later starts.</summary>
        internal void SetCacheLimit(int megabytes)
        {
            RoamingSettings.StorageSettings.CacheLimitMb = megabytes;
            RoamingSettings.SaveSetting(RoamingSettings.StorageSettings);
            Songs.CacheLimit = RoamingSettings.StorageSettings.CacheLimitBytes;
        }

        /// <summary>Changes how the loudness of songs is evened out, from now on and for later starts.</summary>
        internal void SetReplayGain(Model.Settings.ReplayGainMode mode)
        {
            RoamingSettings.PlayerSettings.ReplayGain = mode;
            RoamingSettings.SaveSetting(RoamingSettings.PlayerSettings);
            Player.ReplayGain = mode;
        }

        /// <summary>Turns log files on or off, from now on and for later starts.</summary>
        internal void SetLogging(bool enabled)
        {
            RoamingSettings.LoggingSettings.Enabled = enabled;
            RoamingSettings.SaveSetting(RoamingSettings.LoggingSettings);
            ApplyLogging();
        }

        private void ApplyLogging()
        {
            LogFile.Enabled = RoamingSettings.LoggingSettings.Enabled;
            ApiLog.Write = LogFile.Enabled ? LogFile.App.Write : null;
        }

        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            // Most handlers are async void, so a server or network error would otherwise close the app.
            e.Handled = true;
            Debug.WriteLine(e.Exception);
            LogFile.App.Write($"Unhandled error: {e.Exception}");
            if (IsConnectionError(e.Exception) && Window != null)
            {
                // The server being down or slow is expected now and then: say so without blocking the window.
                Window.DispatcherQueue.TryEnqueue(() => Window.ShowNotice(DescribeError(e.Exception)));
            }
            else
            {
                ShowError("Something went wrong", e.Exception);
            }
        }

        private static bool IsConnectionError(Exception exception) =>
            exception is SubsonicApiException or TaskCanceledException or HttpRequestException;

        private bool errorDialogOpen = false;

        /// <summary>Shows an error dialog in the main window. Only one is shown at a time.</summary>
        public void ShowError(string title, Exception exception)
        {
            Window?.DispatcherQueue.TryEnqueue(async () =>
            {
                if (errorDialogOpen || Window.Content?.XamlRoot is not XamlRoot root)
                {
                    return;
                }
                errorDialogOpen = true;
                try
                {
                    await new ContentDialog
                    {
                        Title = title,
                        Content = DescribeError(exception),
                        CloseButtonText = "OK",
                        XamlRoot = root,
                    }.ShowAsync();
                }
                catch (Exception)
                {
                    // Another dialog is already open in this window.
                }
                finally
                {
                    errorDialogOpen = false;
                }
            });
        }

        /// <summary>An error in words for the user, e.g. "Could not reach the server: …".</summary>
        public static string DescribeError(Exception exception) => exception switch
        {
            SubsonicApiException ex => $"The server returned an error: {ex.Message}",
            TaskCanceledException => "The server did not respond in time.",
            HttpRequestException ex => $"Could not reach the server: {ex.Message}",
            _ => exception.Message,
        };

        private void MediaPlayer_VolumeChanged(MediaPlayer sender, object args)
        {
            RoamingSettings.PlayerSettings.Volume = sender.Volume;
            RoamingSettings.SaveSetting(RoamingSettings.PlayerSettings);
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            Window = new MainWindow();
            Window.Activate();
        }
    }
}
