using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using WinSonic.Model.Api;

namespace WinSonic.Player
{
    /// <summary>
    /// Internet radio. A station is an endless stream, so it isn't part of the queue: while one plays, the queue is
    /// kept aside, and <see cref="StopRadio"/> brings it back, paused where it was. The private _current keeps the
    /// place in the queue meanwhile, while <see cref="CurrentSong"/> is null.
    /// </summary>
    public sealed partial class PlayerService
    {
        // Time for a dropped station to come back before trying again.
        private static readonly TimeSpan RadioRetryDelay = TimeSpan.FromSeconds(2);

        private RadioStation? _station;
        // Counts connections, so one that was replaced or stopped while still connecting is dropped.
        private int _radioVersion;
        private bool _radioConnecting;
        // The station's audio has started on this connection.
        private bool _radioStarted;
        // Paused by the user, or stopped by itself: playing again takes a new connection, to hear the live broadcast
        // instead of what was buffered.
        private bool _radioPaused;
        private bool _radioStale;
        private MediaPlaybackItem? _radioItem;
        private string _radioTitle = "";
        private CancellationTokenSource? _titles;
        // Where the queue's current song was when the station started.
        private TimeSpan _returnPosition;

        /// <summary>The station that is on, or null while the queue plays.</summary>
        public RadioStation? CurrentStation
        {
            get { lock (_lock) { return _station; } }
        }

        /// <summary>What to show as playing, or null if there is nothing.</summary>
        public NowPlayingInfo? NowPlaying
        {
            get
            {
                if (CurrentStation is RadioStation station)
                {
                    return _radioTitle.Length > 0
                        ? new(_radioTitle, station.Name, "", station.CoverImageUri)
                        : new(station.Name, station.Server.Name, "", station.CoverImageUri);
                }
                return CurrentSong is Song song ? new(song.Title, song.Artist, song.Album, song.CoverImageUri) : null;
            }
        }

        /// <summary><see cref="NowPlaying"/> changed: another song or station, or a new track on the station.</summary>
        public event EventHandler? NowPlayingChanged;
        /// <summary>A station can't be played or stopped playing; the text says which.</summary>
        public event EventHandler<string>? RadioFailed;

        /// <summary>Plays a station. The queue stays as it is.</summary>
        public void PlayRadio(RadioStation station)
        {
            if (station.StreamUri == null)
            {
                RadioFailed?.Invoke(this, $"\u201c{station.Name}\u201d has no web address that can be played.");
                return;
            }
            MusicStarts++;
            if (CurrentStation == null)
            {
                // A queue that played to its end starts its last song over.
                TimeSpan position = _idle ? TimeSpan.Zero : Position;
                lock (_lock)
                {
                    _returnPosition = position;
                    _resumeAt = null;
                    _station = station;
                }
                _attached = null;
                SetSkipping(MediaCommandEnablingRule.Never);
            }
            else
            {
                lock (_lock)
                {
                    _station = station;
                }
            }
            _automaticRecoveries = 0;
            UpdateLevels();
            ConnectRadio();
            Raise(CurrentSongChanged, null);
        }

        /// <summary>Turns the radio off and brings the queue back, paused where it was.</summary>
        public void StopRadio()
        {
            if (CurrentStation == null)
            {
                return;
            }
            QueueSnapshot queue = TakeSnapshot();
            LeaveRadio();
            if (queue.Songs.Count > 0)
            {
                Restore(queue);
                Raise(CurrentSongChanged, CurrentSong); // Windows may not report it while paused.
            }
            else
            {
                Raise(QueueChanged);
                Raise(CurrentSongChanged, null);
            }
            Raise(IsPlayingChanged);
        }

        /// <summary>Lets go of the station. The queue has to be attached again afterwards.</summary>
        private void LeaveRadio()
        {
            if (CurrentStation == null)
            {
                return;
            }
            ResetRadioConnection();
            lock (_lock)
            {
                _station = null;
            }
            MediaPlayer.Pause();
            MediaPlayer.Source = null;
            _attached = null;
            SetSkipping(MediaCommandEnablingRule.Auto);
        }

        private void SetSkipping(MediaCommandEnablingRule rule)
        {
            MediaPlayer.CommandManager.NextBehavior.EnablingRule = rule;
            MediaPlayer.CommandManager.PreviousBehavior.EnablingRule = rule;
        }

        private void ResetRadioConnection()
        {
            _radioVersion++;
            _radioConnecting = false;
            _radioStarted = false;
            _radioPaused = false;
            _radioStale = false;
            _radioItem = null;
            _radioTitle = "";
            _stalledSince = null;
            StopTitles();
        }

        private void StopTitles()
        {
            _titles?.Cancel();
            _titles = null;
        }

        private void ToggleRadio()
        {
            // Pressed while the station hangs loading: try again now.
            if (_stalledSince is DateTime since && DateTime.UtcNow - since > TimeSpan.FromSeconds(3))
            {
                RecoverStation(automatic: false);
            }
            else if (IsPlaying)
            {
                PauseRadio();
            }
            else if (_radioPaused || _radioStale)
            {
                RecoverStation(automatic: false);
            }
            else
            {
                MediaPlayer.Play();
            }
        }

        private void PauseRadio()
        {
            _radioPaused = true;
            StopTitles();
            if (_radioConnecting)
            {
                _radioVersion++; // Don't start playing once connected.
                _radioConnecting = false;
                Raise(IsPlayingChanged);
                return;
            }
            MediaPlayer.Pause();
        }

        private async void ConnectRadio(TimeSpan delay = default)
        {
            if (CurrentStation is not RadioStation station || station.StreamUri == null)
            {
                return;
            }
            ResetRadioConnection();
            int version = _radioVersion;
            _radioConnecting = true;
            MediaPlayer.Source = null;
            Raise(IsPlayingChanged);
            Raise(NowPlayingChanged);
            try
            {
                await Task.Delay(delay);
                if (version != _radioVersion)
                {
                    return;
                }
                var address = await RadioStream.Resolve(station.StreamUri);
                if (version != _radioVersion)
                {
                    return; // Another station, or the queue, took over meanwhile.
                }
                PlaybackLog.Write($"Radio: station {station.Id}");
                _radioItem = CreateRadioItem(station, address);
                _radioConnecting = false;
                MediaPlayer.Source = _radioItem;
                MediaPlayer.Play();
                ReadTitles(address);
            }
            catch (Exception ex) when (version == _radioVersion)
            {
                PlaybackLog.Write($"Radio: station {station.Id} failed: {ex.Message}");
                _radioConnecting = false;
                _radioStale = true;
                RadioFailed?.Invoke(this, $"\u201c{station.Name}\u201d could not be played.");
                Raise(IsPlayingChanged);
            }
        }

        private static MediaPlaybackItem CreateRadioItem(RadioStation station, Uri address)
        {
            var item = new MediaPlaybackItem(MediaSource.CreateFromUri(address));
            var props = item.GetDisplayProperties();
            props.Type = MediaPlaybackType.Music;
            props.MusicProperties.Title = station.Name;
            props.MusicProperties.Artist = station.Server.Name;
            if (station.CoverImageUri != null)
            {
                props.Thumbnail = RandomAccessStreamReference.CreateFromUri(station.CoverImageUri);
            }
            item.ApplyDisplayProperties(props);
            return item;
        }

        /// <summary>Follows the station's track titles while it plays.</summary>
        private async void ReadTitles(Uri address)
        {
            var cancel = _titles = new CancellationTokenSource();
            int version = _radioVersion;
            try
            {
                // Read again if the connection for the titles drops, though not for a station that doesn't send any.
                while (await RadioStream.ReadTitles(address, title => OnUiThread(() => SetRadioTitle(version, title)), cancel.Token))
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), cancel.Token);
                }
            }
            catch (Exception ex)
            {
                if (!cancel.IsCancellationRequested)
                {
                    PlaybackLog.Write($"Radio: no track titles: {ex.Message}");
                }
            }
        }

        private void SetRadioTitle(int version, string title)
        {
            if (version != _radioVersion || title == _radioTitle || CurrentStation == null || _radioItem == null)
            {
                return;
            }
            _radioTitle = title;
            var shown = NowPlaying!;
            var props = _radioItem.GetDisplayProperties();
            props.MusicProperties.Title = shown.Title;
            props.MusicProperties.Artist = shown.Subtitle;
            _radioItem.ApplyDisplayProperties(props);
            Raise(NowPlayingChanged);
        }

        /// <summary>Connects to the station again. Automatic tries are limited, like for songs.</summary>
        private void RecoverStation(bool automatic)
        {
            _stalledSince = null;
            if (automatic && _automaticRecoveries >= MaxAutomaticRecoveries)
            {
                var station = CurrentStation!;
                ResetRadioConnection();
                _radioStale = true;
                MediaPlayer.Pause();
                RadioFailed?.Invoke(this, $"\u201c{station.Name}\u201d stopped playing.");
                Raise(IsPlayingChanged);
                return;
            }
            _automaticRecoveries = automatic ? _automaticRecoveries + 1 : 0;
            ConnectRadio(automatic ? RadioRetryDelay : TimeSpan.Zero);
        }

        // The station's stream failed or ended, neither of which a station is meant to do.
        private void RadioStreamStopped()
        {
            if (CurrentStation != null && !_radioConnecting && !_radioPaused)
            {
                RecoverStation(automatic: true);
            }
        }

        private void RadioStateChanged()
        {
            if (CurrentStation == null || _radioConnecting)
            {
                return;
            }
            var state = MediaPlayer.PlaybackSession.PlaybackState;
            if (state == MediaPlaybackState.Playing)
            {
                _radioStarted = true;
            }
            else if (state == MediaPlaybackState.Paused && _radioStarted)
            {
                _radioStale = true;
                StopTitles();
            }
        }

        // Windows' media controls. Raised on a background thread.
        private void CommandManager_PlayReceived(MediaPlaybackCommandManager sender, MediaPlaybackCommandManagerPlayReceivedEventArgs args)
        {
            if (CurrentStation != null && (_radioPaused || _radioStale))
            {
                args.Handled = true;
                OnUiThread(() => RecoverStation(automatic: false));
            }
        }

        private void CommandManager_PauseReceived(MediaPlaybackCommandManager sender, MediaPlaybackCommandManagerPauseReceivedEventArgs args)
        {
            if (CurrentStation != null)
            {
                OnUiThread(PauseRadio);
            }
        }
    }
}
