using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using WinSonic.Model;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using WinSonic.Model.Api;
using WinSonic.Model.Player;
using WinSonic.Persistence;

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
        public MediaPlayer MediaPlayer { get; private set; } = new();
        public MediaPlaybackList MediaPlaybackList { get; private set; } = new();
        private uint repeatIndex = 0;
        public bool ForcefulSongChange { get; set; } = false;

        private RepeatMode _repeatMode;
        public RepeatMode RepeatMode
        {
            get => _repeatMode;
            set
            {
                _repeatMode = value;
                MediaPlaybackList.AutoRepeatEnabled = _repeatMode != RepeatMode.OFF;
            }
        }

        private bool autoPlayNext = false;

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            InitializeComponent();
            UnhandledException += App_UnhandledException;
            TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();
            MediaPlaybackList.CurrentItemChanged += MediaPlaybackList_CurrentItemChanged;
            PlayerPlaylist.Instance.SongAdded += Instance_SongAdded;
            PlayerPlaylist.Instance.SongRemoved += Instance_SongRemoved;
            PlayerPlaylist.Instance.SongIndexChanged += Instance_SongIndexChanged;
            MediaPlayer.MediaEnded += MediaPlayer_MediaEnded;
            MediaPlayer.VolumeChanged += MediaPlayer_VolumeChanged;
            MediaPlayer.Volume = RoamingSettings.PlayerSettings.Volume;
            MediaPlayer.PlaybackSession.PositionChanged += PlaybackSession_PositionChanged;
        }

        private Song? currentSong;
        private int playSubmitted = 0;

        /// <summary>
        /// Records the play on the server once the song has played for half its length or 4 minutes,
        /// whichever comes first (the usual scrobbling rule). OpenSubsonic servers do not count
        /// the stream endpoint as a play, so this is what increments play counts.
        /// </summary>
        private async void PlaybackSession_PositionChanged(MediaPlaybackSession sender, object args)
        {
            var song = currentSong;
            if (song == null || Volatile.Read(ref playSubmitted) == 1)
            {
                return;
            }
            double durationSeconds = song.Duration > 0 ? song.Duration : sender.NaturalDuration.TotalSeconds;
            if (durationSeconds <= 0)
            {
                return;
            }
            double threshold = Math.Min(durationSeconds / 2, 240);
            if (sender.Position.TotalSeconds >= threshold && Interlocked.Exchange(ref playSubmitted, 1) == 0)
            {
                await TryScrobble(song, submission: true);
            }
        }

        /// <summary>Scrobbling is best effort: a failure is logged, not shown.</summary>
        private static async Task TryScrobble(Song song, bool submission)
        {
            try
            {
                await SubsonicApiHelper.Scrobble(song.Server, song.Id, submission);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Scrobble failed for {song.Id}: {ex.Message}");
            }
        }

        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            // Most handlers are async void, so a server or network error would otherwise close the app.
            e.Handled = true;
            Debug.WriteLine(e.Exception);
            ShowError("Something went wrong", e.Exception);
        }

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

        private static string DescribeError(Exception exception) => exception switch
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

        private void MediaPlayer_MediaEnded(MediaPlayer sender, object args)
        {
            autoPlayNext = true;
        }

        private async void MediaPlaybackList_CurrentItemChanged(MediaPlaybackList sender, CurrentMediaPlaybackItemChangedEventArgs args)
        {
            if (MediaPlaybackList.CurrentItem != null)
            {
                if (RepeatMode != RepeatMode.ONE || ForcefulSongChange || MediaPlaybackList.CurrentItemIndex == repeatIndex)
                {
                    ForcefulSongChange = false;
                    repeatIndex = MediaPlaybackList.CurrentItemIndex;
                    PlayerPlaylist.Instance.SongIndex = (int)MediaPlaybackList.CurrentItemIndex;
                    var song = PlayerPlaylist.Instance.Songs[PlayerPlaylist.Instance.SongIndex];
                    currentSong = song;
                    Interlocked.Exchange(ref playSubmitted, 0);
                    await TryScrobble(song, submission: false);
                }
                else
                {
                    MediaPlaybackList.MoveTo(repeatIndex);
                }
            }
        }

        private void Instance_SongRemoved(object? sender, int index)
        {
            if (MediaPlaybackList.CurrentItemIndex == index)
            {
                if (index < MediaPlaybackList.Items.Count - 1)
                {
                    MediaPlaybackList.MoveNext();
                }
                else
                {
                    MediaPlaybackList.MoveTo(0);
                    Window?.DispatcherQueue.TryEnqueue(() => MediaPlayer.Pause());
                }
            }
            MediaPlaybackList.Items.RemoveAt(index);
            if (MediaPlaybackList.Items.Count == 0)
            {
                autoPlayNext = true;
            }
        }

        private void Instance_SongAdded(object? sender, Song song, int index)
        {
            MediaPlaybackList.Items.Insert(index, CreatePlaybackItem(song));
            if (MediaPlayer.Source == null)
            {
                MediaPlayer.Source = MediaPlaybackList;
                Window?.DispatcherQueue.TryEnqueue(() => MediaPlayer.Play());
            }
            if (autoPlayNext)
            {
                autoPlayNext = false;
                MediaPlaybackList.MoveTo((uint)index);
                Window?.DispatcherQueue.TryEnqueue(() => MediaPlayer.Play());
            }
        }

        private void Instance_SongIndexChanged(object? sender, int index)
        {
            MediaPlaybackList.MoveTo((uint)index);
        }
        private static MediaPlaybackItem CreatePlaybackItem(Song song)
        {
            // Tell Media Foundation the content type instead of letting it sniff the HTTP response,
            // which can fail with "format not supported" when it reopens the stream after a seek.
            var mediaSource = string.IsNullOrEmpty(song.ContentType)
                ? MediaSource.CreateFromUri(song.StreamUri)
                : MediaSource.CreateFromStreamReference(RandomAccessStreamReference.CreateFromUri(song.StreamUri), song.ContentType);
            var playbackItem = new MediaPlaybackItem(mediaSource);

            var props = playbackItem.GetDisplayProperties();
            props.Type = MediaPlaybackType.Music;
            props.MusicProperties.Title = song.Title;
            props.MusicProperties.Artist = song.Artist;

            if (song.CoverImageUri != null)
            {
                props.Thumbnail = RandomAccessStreamReference.CreateFromUri(song.CoverImageUri);
            }

            playbackItem.ApplyDisplayProperties(props);
            return playbackItem;
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            Window = new MainWindow();
            Window.Activate();
            ConfigureSystemMediaTransportControls();
        }

        private void ConfigureSystemMediaTransportControls()
        {
            var smtc = MediaPlayer.SystemMediaTransportControls;
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = true;
            smtc.IsPauseEnabled = true;
            smtc.IsNextEnabled = true;
            smtc.IsPreviousEnabled = true;
            MediaPlayer.AudioCategory = MediaPlayerAudioCategory.Media;
        }
    }

    public enum RepeatMode
    {
        OFF,
        ALL,
        ONE
    }
}
