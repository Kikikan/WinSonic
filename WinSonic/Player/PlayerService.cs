using Microsoft.UI.Dispatching;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using WinSonic.Model.Api;
using WinSonic.ViewModels;

namespace WinSonic.Player
{
    public enum RepeatMode
    {
        OFF,
        ALL,
        ONE
    }

    /// <summary>The queue and where playback was in it, to bring it back after it was cleared.</summary>
    public sealed record QueueSnapshot(IReadOnlyList<Song> Songs, int CurrentIndex, TimeSpan Position, bool WasPlaying);

    /// <summary>
    /// Owns the play queue and playback. The queue's songs and their playback items are kept together in one list,
    /// so the song shown as playing is always the one Windows is playing. Pages and controls change the queue only
    /// through this class and follow it through <see cref="QueueChanged"/> and <see cref="CurrentSongChanged"/>,
    /// which are raised on the UI thread. Internet radio is in PlayerService.Radio.cs, ReplayGain in PlayerService.Loudness.cs.
    /// </summary>
    public sealed partial class PlayerService : WinSonic.ViewModels.IPlayQueue
    {
        /// <summary>One place in the queue.</summary>
        private sealed class Entry(Song song)
        {
            public Song Song { get; } = song;
            public MediaPlaybackItem Item { get; set; } = null!;
            /// <summary>
            /// For a song that may need converting: asked for the stream only when Windows is about to open it.
            /// Null for one that plays as it is. Kept here so it stays alive.
            /// </summary>
            public MediaBinder? Binder { get; set; }
            /// <summary>Where in the song to start.</summary>
            public TimeSpan StartAt { get; init; }
            /// <summary>Replaces the playing entry after a seek in a converted stream.</summary>
            public bool IsReload { get; init; }
            /// <summary>Set until the list reports this reload as current: it isn't a new song to announce.</summary>
            public bool Silent { get; set; }
            /// <summary>What is being played, once chosen.</summary>
            public SongStream? Stream { get; set; }
            /// <summary>It plays from a file on this device.</summary>
            public bool IsFile { get; init; }
            /// <summary>It was the current song before, so it isn't continued from <see cref="StartAt"/> any more.</summary>
            public bool Started { get; set; }
            /// <summary>The server converts it while sending.</summary>
            public bool IsConverted => Stream?.Transcoded ?? (Binder != null && (IsReload || StartAt > TimeSpan.Zero));
            /// <summary>
            /// Windows can't seek it, so seeking takes a new item: a converted stream can't be sought, and an original
            /// file given to Windows through a binder froze at the new position on a real server.
            /// </summary>
            public bool SeeksByReload => IsConverted || Binder != null;
        }

        // A stuck song is restarted automatically this many times in a row; after that it waits for the user.
        private const int MaxAutomaticRecoveries = 3;
        // How long a song may be opening or buffering without progress before it counts as stuck.
        private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(10);

        // How long a stream has to play, without sound, before it is sought to where it continues. Windows' player has
        // trouble with FLAC: sought while paused after opening, it reads the whole file up to that point, which can take
        // minutes, and sought while it still fills its buffers, it fails (DecodeError 0x80004004). On a slow connection
        // half a second wasn't always enough, and a second was. Doubled with each automatic try.
        private static readonly TimeSpan ResumeDelay = TimeSpan.FromSeconds(1);

        private readonly object _lock = new();
        private readonly List<Entry> _entries = [];
        // Events are raised on this thread, so pages can update their UI directly.
        private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("Create the PlayerService on the UI thread.");
        private MediaPlaybackList _list;
        // The list last given to MediaPlayer.Source. Tracked here because comparing with MediaPlayer.Source
        // depends on Windows returning the same wrapper object.
        private MediaPlaybackList? _attached;
        private Entry? _current;
        // True when nothing is lined up to play: at start, after Clear, or after the last song ended.
        // Songs added while idle start playing.
        private bool _idle = true;
        private int _playSubmitted;
        private RepeatMode _repeatMode;
        // Where the current song last played successfully, to resume there if its stream fails.
        private long _lastPositionTicks;
        private TimeSpan _lastSeekTarget;
        private long _lastSeekAt;
        // Checks every second whether the playing song got stuck; see CheckForStall.
        private readonly DispatcherQueueTimer _watchdog;
        private DateTime? _stalledSince;
        private int _automaticRecoveries;
        private int _playingTicks;
        // Automatic recovery gave up: the song is paused, and Play restarts it.
        private bool _needsRecovery;
        // Where a restored song should continue from, applied once it can be sought. (Giving the item a start time
        // instead makes Windows treat it as a clip that begins there: the position and length are then counted
        // from that point, and the player jumps to the clip's end.)
        private (MediaPlaybackItem Item, TimeSpan Position)? _resumeAt;
        // The song that plays without sound until it was sought to _resumeAt; see ResumeDelay.
        private MediaPlaybackItem? _silentItem;
        private bool _isMuted;
        // A queue was brought back paused, and nothing asked for playing since: Windows opening the song isn't playing,
        // and a song that fails to open is tried again without starting to play.
        private volatile bool _startPaused;
        // The server hears of the song of a queue that was brought back paused only once it plays.
        private int _announceWhenPlaying;
        // False once an Opus stream couldn't be played: converted songs are then asked for in MP3.
        private volatile bool _allowOpus = true;

        // Songs on this device, which are played instead of a stream.
        private SongStore? _files;

        public MediaPlayer MediaPlayer { get; } = new();

        /// <summary>The queue changed: songs were added, removed or replaced.</summary>
        public event EventHandler? QueueChanged;
        /// <summary>A different song (or the same one again, when repeating) started, or the queue emptied.</summary>
        public event EventHandler<Song?>? CurrentSongChanged;
        /// <summary>Playback started or stopped (paused, ended, or the queue was cleared).</summary>
        public event EventHandler? IsPlayingChanged;
        /// <summary><see cref="IsMuted"/> changed.</summary>
        public event EventHandler? IsMutedChanged;
        /// <summary><see cref="RepeatMode"/> changed.</summary>
        public event EventHandler? RepeatModeChanged;

        public PlayerService()
        {
            _list = CreateList();
            MediaPlayer.AudioCategory = MediaPlayerAudioCategory.Media;
            QueueChanged += (_, _) => UpdateLevels();
            Ratings.Changed += (_, change) =>
            {
                foreach (var song in Queue)
                {
                    change.ApplyTo(song);
                }
            };
            RepeatModeChanged += (_, _) => UpdateLevels();
            CurrentSongChanged += (_, _) => NowPlayingChanged?.Invoke(this, EventArgs.Empty);
            MediaPlayer.MediaEnded += (_, _) =>
            {
                PlaybackLog.Write("Ended");
                if (CurrentStation != null)
                {
                    OnUiThread(RadioStreamStopped);
                    return;
                }
                lock (_lock) { _idle = true; }
            };
            MediaPlayer.MediaFailed += (_, args) =>
            {
                PlaybackLog.Write($"MediaFailed {args.Error} 0x{args.ExtendedErrorCode?.HResult:X8} {args.ErrorMessage}");
                OnUiThread(RadioStreamStopped);
            };
            MediaPlayer.PlaybackSession.PlaybackStateChanged += (session, _) => PlaybackLog.Write(
                $"State {session.PlaybackState} at {session.Position:mm\\:ss\\.f} of {session.NaturalDuration:mm\\:ss\\.f}");
            MediaPlayer.PlaybackSession.BufferingStarted += (session, _) => PlaybackLog.Write($"Buffering at {session.Position:mm\\:ss\\.f}");
            MediaPlayer.PlaybackSession.SeekCompleted += (session, _) =>
            {
                PlaybackLog.Write($"SeekCompleted at {session.Position:mm\\:ss\\.f}");
                lock (_lock)
                {
                    if (_resumeAt == null)
                    {
                        _silentItem = null;
                        UpdateMute();
                    }
                }
            };
            MediaPlayer.PlaybackSession.NaturalDurationChanged += (session, _) =>
            {
                PlaybackLog.Write($"NaturalDuration {session.NaturalDuration:mm\\:ss\\.f}");
                ApplyResumePosition();
            };
            MediaPlayer.PlaybackSession.PositionChanged += PlaybackSession_PositionChanged;
            MediaPlayer.PlaybackSession.PlaybackStateChanged += (_, _) =>
            {
                if (MediaPlayer.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
                {
                    _startPaused = false; // Also when started from Windows' media controls.
                    if (CurrentSong is Song song && Interlocked.Exchange(ref _announceWhenPlaying, 0) == 1)
                    {
                        _ = TryScrobble(song, submission: false);
                    }
                }
                OnUiThread(RadioStateChanged);
                Raise(IsPlayingChanged);
            };
            MediaPlayer.CommandManager.PlayReceived += CommandManager_PlayReceived;
            MediaPlayer.CommandManager.PauseReceived += CommandManager_PauseReceived;
            MediaPlayer.CommandManager.PositionReceived += CommandManager_PositionReceived;
            var smtc = MediaPlayer.SystemMediaTransportControls;
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = true;
            smtc.IsPauseEnabled = true;
            smtc.IsNextEnabled = true;
            smtc.IsPreviousEnabled = true;
            _watchdog = _dispatcher.CreateTimer();
            _watchdog.Interval = TimeSpan.FromSeconds(1);
            _watchdog.Tick += (_, _) => CheckForStall();
            _watchdog.Start();
        }

        /// <summary>
        /// Goes up whenever the user starts other music: a new queue, a picked song or a station. Something that takes a
        /// while to prepare its songs can tell by it that they aren't wanted any more. Used on the UI thread.
        /// </summary>
        public int MusicStarts { get; private set; }

        public IReadOnlyList<Song> Queue
        {
            get { lock (_lock) { return _entries.Select(e => e.Song).ToList(); } }
        }

        public Song? CurrentSong
        {
            get { lock (_lock) { return _station == null ? _current?.Song : null; } }
        }

        /// <summary>Position of the current song in <see cref="Queue"/>, or -1.</summary>
        public int CurrentIndex
        {
            get { lock (_lock) { return _current == null || _station != null ? -1 : _entries.IndexOf(_current); } }
        }

        public RepeatMode RepeatMode
        {
            get => _repeatMode;
            set
            {
                _repeatMode = value;
                // Repeat one also needs the list to wrap, so the last song can loop: see List_CurrentItemChanged.
                _list.AutoRepeatEnabled = value != RepeatMode.OFF;
                Raise(RepeatModeChanged);
            }
        }

        public bool IsPlaying => _radioConnecting || MediaPlayer.PlaybackSession.PlaybackState switch
        {
            MediaPlaybackState.Playing => true,
            MediaPlaybackState.Opening or MediaPlaybackState.Buffering => !_startPaused || CurrentStation != null,
            _ => false,
        };

        private void StartPlaying()
        {
            bool wasPaused = _startPaused;
            _startPaused = false;
            MediaPlayer.Play();
            if (wasPaused)
            {
                Raise(IsPlayingChanged); // The song may be opening already, which counts as playing from now on.
            }
        }

        /// <summary>Whether the user turned the sound off. MediaPlayer.IsMuted is also set for moments the player has to be silent.</summary>
        public bool IsMuted
        {
            get => _isMuted;
            set
            {
                if (_isMuted != value)
                {
                    lock (_lock)
                    {
                        _isMuted = value;
                        UpdateMute();
                    }
                    Raise(IsMutedChanged);
                }
            }
        }

        /// <summary>Call with the lock held.</summary>
        private void UpdateMute()
        {
            bool muted = _isMuted || (_station == null && _silentItem != null && _silentItem == _levelled?.Item);
            if (MediaPlayer.IsMuted != muted)
            {
                MediaPlayer.IsMuted = muted;
            }
        }

        /// <summary>Continues a song at a position once it can be sought. Call with the lock held.</summary>
        private void ResumeAt(Entry entry, TimeSpan position)
        {
            _resumeAt = (entry.Item, position);
            _silentItem = entry.IsFile ? null : entry.Item;
        }

        /// <summary>Where playback is in the current song.</summary>
        public TimeSpan Position
        {
            get
            {
                var session = MediaPlayer.PlaybackSession.Position;
                lock (_lock)
                {
                    if (_station != null)
                    {
                        return session;
                    }
                    if (_resumeAt is var (item, at) && item == _current?.Item)
                    {
                        return at; // Not sought yet: where it is going to continue.
                    }
                    if (_current?.Stream is SongStream stream)
                    {
                        // A converted stream may begin part-way into the song; its own time starts at zero.
                        return stream.Offset + session;
                    }
                    // Not opened yet: where it is going to start.
                    return _current != null && (_current.IsReload || _current.StartAt > TimeSpan.Zero) ? _current.StartAt : session;
                }
            }
            set
            {
                if (CurrentStation != null)
                {
                    return; // A live broadcast can't be sought.
                }
                // A seek reopens the stream; a second one to the same spot moments later replays the bit in between.
                long now = Environment.TickCount64;
                if ((value - _lastSeekTarget).Duration() < TimeSpan.FromMilliseconds(250) && now - _lastSeekAt < 1000)
                {
                    return;
                }
                _lastSeekTarget = value;
                _lastSeekAt = now;
                PlaybackLog.Write($"Seek to {value:mm\\:ss\\.f} from {Position:mm\\:ss\\.f} ({MediaPlayer.PlaybackSession.PlaybackState})");
                lock (_lock)
                {
                    if (_current is { SeeksByReload: true } converted)
                    {
                        if (value > TimeSpan.Zero && converted.Stream is { CanStartAt: false }
                            && FindFile(converted.Song) == null)
                        {
                            PlaybackLog.Write("Can't seek: this server can't start a converted stream part-way.");
                        }
                        else
                        {
                            Reload(converted, value);
                        }
                        return;
                    }
                    if (_resumeAt is var (item, _) && item == _current?.Item)
                    {
                        _resumeAt = (item, value); // It can't be sought yet: continue here instead.
                        Interlocked.Exchange(ref _lastPositionTicks, value.Ticks);
                        return;
                    }
                }
                Interlocked.Exchange(ref _lastPositionTicks, value.Ticks);
                MediaPlayer.PlaybackSession.Position = value;
            }
        }

        /// <summary>
        /// The current song's length: what the server reported, which is exact, or else what the player worked out.
        /// </summary>
        public TimeSpan Duration
        {
            get
            {
                if (CurrentStation != null)
                {
                    return TimeSpan.Zero; // Live: it has no length.
                }
                var song = CurrentSong;
                return song != null && song.Duration > 0
                    ? TimeSpan.FromSeconds(song.Duration)
                    : MediaPlayer.PlaybackSession.NaturalDuration;
            }
        }

        public void TogglePlayPause()
        {
            if (CurrentStation != null)
            {
                ToggleRadio();
                return;
            }
            // Pressed while the song hangs loading: the user wants it to play, not to pause. Try again now.
            if (_stalledSince is DateTime since && DateTime.UtcNow - since > TimeSpan.FromSeconds(3))
            {
                RecoverPlayingSong(automatic: false);
                return;
            }
            if (IsPlaying)
            {
                MediaPlayer.Pause();
                return;
            }
            lock (_lock)
            {
                if (_entries.Count == 0)
                {
                    return;
                }
                // Playing an ended song again, whose stream began part-way, would start there.
                if (_idle && _current?.Stream?.Offset > TimeSpan.Zero)
                {
                    Reload(_current, TimeSpan.Zero);
                }
                _idle = false;
            }
            if (_needsRecovery)
            {
                RecoverPlayingSong(automatic: false);
                return;
            }
            Attach();
            StartPlaying();
        }

        /// <summary>Plays the next song in the queue. At the end of the queue, wraps around only when repeating.</summary>
        public void Next()
        {
            if (CurrentStation != null)
            {
                return;
            }
            lock (_lock)
            {
                int index = _current == null ? -1 : _entries.IndexOf(_current);
                if (index < 0 || (index == _entries.Count - 1 && _repeatMode == RepeatMode.OFF))
                {
                    return;
                }
                _idle = false;
            }
            _list.MoveNext();
            StartPlaying();
        }

        /// <summary>Like most players: restarts the song if it has played a few seconds, otherwise plays the previous one.</summary>
        public void Previous()
        {
            if (CurrentStation != null)
            {
                return;
            }
            int index;
            lock (_lock)
            {
                index = _current == null ? -1 : _entries.IndexOf(_current);
                if (index < 0)
                {
                    return;
                }
                _idle = false;
            }
            if (Position > TimeSpan.FromSeconds(3) || index == 0)
            {
                Position = TimeSpan.Zero;
            }
            else
            {
                _list.MovePrevious();
            }
            StartPlaying();
        }

        /// <summary>Puts the songs after the playing one in random order. Played songs and the playing one stay put.</summary>
        public void ShuffleUpcoming()
        {
            List<int> order;
            lock (_lock)
            {
                int current = _current == null ? -1 : _entries.IndexOf(_current);
                order = [.. Enumerable.Range(0, current + 1)];
                order.AddRange(Enumerable.Range(current + 1, _entries.Count - current - 1).OrderBy(_ => Random.Shared.Next()));
            }
            Reorder(order);
        }

        /// <summary>
        /// Rearranges the queue: <paramref name="order"/> lists the current positions in their new order.
        /// The playing song keeps playing, even when it moves.
        /// </summary>
        public void Reorder(IReadOnlyList<int> order)
        {
            lock (_lock)
            {
                if (order.Count != _entries.Count || order.Distinct().Count() != order.Count
                    || order.Any(i => i < 0 || i >= _entries.Count))
                {
                    return;
                }
                var reordered = order.Select(i => _entries[i]).ToList();
                // Removing the item Windows is playing would skip it. So keep that item in the list and move the
                // others around it: remove them all, then put back the ones before it and append the ones after it.
                var pinned = _list.CurrentItem is MediaPlaybackItem item && _entries.Any(e => e.Item == item) ? item : null;
                for (int i = _list.Items.Count - 1; i >= 0; i--)
                {
                    if (_list.Items[i] != pinned)
                    {
                        _list.Items.RemoveAt(i);
                    }
                }
                int pinnedAt = pinned == null ? -1 : reordered.FindIndex(e => e.Item == pinned);
                for (int i = 0; i < reordered.Count; i++)
                {
                    if (pinned == null || i > pinnedAt)
                    {
                        _list.Items.Add(reordered[i].Item);
                    }
                    else if (i < pinnedAt)
                    {
                        _list.Items.Insert(i, reordered[i].Item);
                    }
                }
                _entries.Clear();
                _entries.AddRange(reordered);
            }
            Raise(QueueChanged);
        }

        /// <summary>Removes several songs, by position. Removing the playing song moves on to the next one that stays.</summary>
        public void Remove(IEnumerable<int> indices)
        {
            // From the back, so removing one doesn't shift the positions of the others.
            foreach (int index in indices.Distinct().OrderByDescending(i => i))
            {
                Remove(index);
            }
        }

        public QueueSnapshot TakeSnapshot()
        {
            lock (_lock)
            {
                var songs = _entries.Select(e => e.Song).ToList();
                int index = _current == null ? -1 : _entries.IndexOf(_current);
                return _station != null
                    ? new(songs, index, _returnPosition, WasPlaying: false)
                    // A queue that played to its end starts its last song over.
                    : new(songs, index, _idle ? TimeSpan.Zero : Position, IsPlaying);
            }
        }

        /// <summary>Brings back the queue of an earlier session, paused where it was.</summary>
        public void Resume(PlayQueueState queue)
        {
            Restore(new(queue.Songs, queue.CurrentIndex, queue.Position, WasPlaying: false));
            if (CurrentStation == null)
            {
                Raise(CurrentSongChanged, CurrentSong); // Windows may not report it while paused.
            }
        }

        /// <summary>Brings back a queue from <see cref="TakeSnapshot"/>, at the song and position it was at.</summary>
        public void Restore(QueueSnapshot snapshot)
        {
            if (snapshot.Songs.Count == 0)
            {
                return;
            }
            int start = Math.Clamp(snapshot.CurrentIndex, 0, snapshot.Songs.Count - 1);
            lock (_lock)
            {
                _list = CreateList();
                _entries.Clear();
                _resumeAt = null;
                _silentItem = null; // Both set again for the starting song, if it has to be sought.
                for (int i = 0; i < snapshot.Songs.Count; i++)
                {
                    var entry = CreateEntry(snapshot.Songs[i], i == start ? snapshot.Position : TimeSpan.Zero);
                    _entries.Add(entry);
                    _list.Items.Add(entry.Item);
                }
                _list.StartingItem = _entries[start].Item;
                _current = _entries[start];
                _idle = false;
                if (_station != null)
                {
                    // Bringing back a cleared queue doesn't interrupt the station: it is attached when the radio stops.
                    _returnPosition = snapshot.Position;
                    _resumeAt = null;
                }
                else
                {
                    _startPaused = !snapshot.WasPlaying;
                    Interlocked.Exchange(ref _announceWhenPlaying, snapshot.WasPlaying ? 0 : 1);
                    Interlocked.Exchange(ref _lastPositionTicks, snapshot.Position.Ticks);
                    Interlocked.Exchange(ref _playSubmitted, CountsAsPlayed(_current.Song.Duration, snapshot.Position) ? 1 : 0);
                }
            }
            if (CurrentStation != null)
            {
                Raise(QueueChanged);
                return;
            }
            Attach();
            if (snapshot.WasPlaying)
            {
                StartPlaying();
            }
            Raise(QueueChanged);
        }

        /// <summary>Replaces the queue with <paramref name="songs"/> and plays the one at <paramref name="startIndex"/>.</summary>
        public void PlayNow(IReadOnlyList<Song> songs, int startIndex = 0)
        {
            if (songs.Count == 0)
            {
                return;
            }
            MusicStarts++;
            LeaveRadio();
            lock (_lock)
            {
                // A fresh list instead of clearing the old one, which would make it report spurious item changes.
                _list = CreateList();
                _entries.Clear();
                foreach (var song in songs)
                {
                    var entry = CreateEntry(song);
                    _entries.Add(entry);
                    _list.Items.Add(entry.Item);
                }
                _list.StartingItem = _entries[Math.Clamp(startIndex, 0, songs.Count - 1)].Item;
                _idle = false;
            }
            Attach();
            StartPlaying();
            Raise(QueueChanged);
        }

        /// <summary>Inserts a song right after the current one and plays it. The rest of the queue stays.</summary>
        public void PlayInserted(Song song)
        {
            int index;
            lock (_lock)
            {
                index = _current == null ? _entries.Count : _entries.IndexOf(_current) + 1;
            }
            Insert(index, new[] { song });
            // Not Next(): after the queue has ended, inserting starts the song already, and Next would skip it.
            PlayAt(index);
        }

        /// <summary>Inserts songs right after the current one. If nothing is playing, they start playing.</summary>
        public void PlayNext(IReadOnlyList<Song> songs)
        {
            int index;
            lock (_lock)
            {
                index = _current == null ? _entries.Count : _entries.IndexOf(_current) + 1;
            }
            Insert(index, songs);
        }

        /// <summary>Adds songs to the end of the queue. If nothing is playing, they start playing.</summary>
        public void Enqueue(IReadOnlyList<Song> songs)
        {
            int index;
            lock (_lock)
            {
                index = _entries.Count;
            }
            Insert(index, songs);
        }

        private void Insert(int index, IReadOnlyList<Song> songs)
        {
            if (songs.Count == 0)
            {
                return;
            }
            Entry first;
            bool startPlaying;
            lock (_lock)
            {
                var entries = songs.Select(song => CreateEntry(song)).ToList();
                for (int i = 0; i < entries.Count; i++)
                {
                    _entries.Insert(index + i, entries[i]);
                    _list.Items.Insert(index + i, entries[i].Item);
                }
                first = entries[0];
                startPlaying = _idle && _station == null;
                _idle = _idle && _station != null;
            }
            if (CurrentStation != null)
            {
                Raise(QueueChanged); // The station keeps playing.
                return;
            }
            Attach();
            if (startPlaying)
            {
                MusicStarts++;
                _list.MoveTo((uint)_list.Items.IndexOf(first.Item));
                StartPlaying();
            }
            Raise(QueueChanged);
        }

        /// <summary>Plays the song at <paramref name="index"/> in the queue.</summary>
        public void PlayAt(int index)
        {
            lock (_lock)
            {
                if (index < 0 || index >= _entries.Count)
                {
                    return;
                }
                _idle = false;
            }
            MusicStarts++;
            if (CurrentStation != null)
            {
                var songs = Queue;
                LeaveRadio();
                Restore(new(songs, index, TimeSpan.Zero, WasPlaying: true));
                return;
            }
            Attach();
            _list.MoveTo((uint)index);
            StartPlaying();
        }

        /// <summary>Removes the song at <paramref name="index"/>. Removing the playing song moves on to the next one.</summary>
        public void Remove(int index)
        {
            bool emptied;
            lock (_lock)
            {
                if (index < 0 || index >= _entries.Count)
                {
                    return;
                }
                var entry = _entries[index];
                if (entry == _current && _station != null)
                {
                    // The radio is on: only the place to come back to moves.
                    _current = index < _entries.Count - 1 ? _entries[index + 1] : _entries.FirstOrDefault(e => e != entry);
                    _returnPosition = TimeSpan.Zero;
                }
                else if (entry == _current)
                {
                    if (index < _entries.Count - 1)
                    {
                        _list.MoveNext();
                    }
                    else
                    {
                        // The last song was playing: go back to the start, paused, like the end of the queue.
                        _list.MoveTo(0);
                        MediaPlayer.Pause();
                        _idle = true;
                    }
                }
                _entries.RemoveAt(index);
                _list.Items.Remove(entry.Item);
                emptied = _entries.Count == 0;
                if (emptied)
                {
                    _current = null;
                    _idle = true;
                }
            }
            Raise(QueueChanged);
            if (emptied && CurrentStation == null)
            {
                Raise(CurrentSongChanged, null);
            }
        }

        /// <summary>Stops playback and empties the queue.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                _list = CreateList();
                _entries.Clear();
                _current = null;
                _idle = true;
                _returnPosition = TimeSpan.Zero;
            }
            if (CurrentStation != null)
            {
                Raise(QueueChanged);
                return;
            }
            MediaPlayer.Source = null;
            _attached = null;
            Raise(QueueChanged);
            Raise(CurrentSongChanged, null);
            Raise(IsPlayingChanged);
        }

        /// <summary>Makes the current list the player's source, unless it already is (re-setting it restarts playback).</summary>
        private void Attach()
        {
            if (_attached != _list)
            {
                lock (_lock)
                {
                    SetLevelled(_entries.FirstOrDefault(e => e.Item == _list.StartingItem));
                }
                MediaPlayer.Source = _list;
                _attached = _list;
            }
        }

        private MediaPlaybackList CreateList()
        {
            var list = new MediaPlaybackList { AutoRepeatEnabled = _repeatMode != RepeatMode.OFF };
            list.CurrentItemChanged += List_CurrentItemChanged;
            list.ItemFailed += List_ItemFailed;
            return list;
        }

        // Raised on a background thread, when Windows reports that it can't play a song.
        private void List_ItemFailed(MediaPlaybackList sender, MediaPlaybackItemFailedEventArgs args)
        {
            PlaybackLog.Write($"ItemFailed {args.Error.ErrorCode} 0x{args.Error.ExtendedError?.HResult:X8} {args.Error.ExtendedError?.Message}");
            OnUiThread(() =>
            {
                Entry? failed;
                lock (_lock)
                {
                    failed = _entries.FirstOrDefault(e => e.Item == args.Item);
                    if (_allowOpus && string.Equals(failed?.Stream?.Codec, "opus", StringComparison.OrdinalIgnoreCase)
                        && args.Error.ErrorCode is MediaPlaybackItemErrorCode.DecodeError
                            or MediaPlaybackItemErrorCode.SourceNotSupportedError)
                    {
                        PlaybackLog.Write("Opus didn't play: asking for MP3 from now on.");
                        _allowOpus = false;
                        if (_files != null)
                        {
                            _files.AllowOpus = false;
                        }
                    }
                }
                if (failed is { IsFile: true })
                {
                    _files?.Reject(failed.Song); // It is streamed instead.
                }
                if (_station == null && sender == _list && (args.Item == _current?.Item || args.Item == _list.StartingItem))
                {
                    RecoverPlayingSong(automatic: true);
                }
            });
        }

        /// <summary>
        /// Notices a song that stopped making progress while opening or buffering. When a stream fails (a dropped
        /// connection, or the server choking on many seeks in a row), Windows often doesn't report an error: the
        /// song just hangs, and playing it again does nothing.
        /// </summary>
        private void CheckForStall()
        {
            var state = MediaPlayer.PlaybackSession.PlaybackState;
            bool hasQueue;
            lock (_lock)
            {
                hasQueue = _entries.Count > 0 || _station != null;
            }
            if (hasQueue && state is MediaPlaybackState.Opening or MediaPlaybackState.Buffering)
            {
                _stalledSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - _stalledSince.Value > StallTimeout)
                {
                    PlaybackLog.Write($"Stalled in {state} since {_stalledSince:HH:mm:ss}");
                    RecoverPlayingSong(automatic: true);
                }
                return;
            }
            _stalledSince = null;
            // Playing fine for a while: the next problem gets the full number of automatic tries again.
            _playingTicks = state == MediaPlaybackState.Playing ? _playingTicks + 1 : 0;
            if (_playingTicks >= 5)
            {
                _automaticRecoveries = 0;
            }
        }

        /// <summary>
        /// Restarts the playing song from where it was, with fresh playback items: what adding the songs again
        /// does, which is what reliably gets a stuck song going. Automatic tries are limited, so a song that can't
        /// be played doesn't loop forever; it then pauses, and Play tries again.
        /// </summary>
        private void RecoverPlayingSong(bool automatic)
        {
            if (CurrentStation != null)
            {
                RecoverStation(automatic);
                return;
            }
            _stalledSince = null;
            PlaybackLog.Write($"Recover (automatic: {automatic}, tries so far: {_automaticRecoveries}) at {TimeSpan.FromTicks(Interlocked.Read(ref _lastPositionTicks)):mm\\:ss\\.f}");
            if (automatic && _automaticRecoveries >= MaxAutomaticRecoveries)
            {
                _needsRecovery = true;
                MediaPlayer.Pause();
                return;
            }
            _automaticRecoveries = automatic ? _automaticRecoveries + 1 : 0;
            _needsRecovery = false;
            bool play = !automatic || !_startPaused;
            QueueSnapshot snapshot;
            lock (_lock)
            {
                int index = _current != null ? _entries.IndexOf(_current)
                    : _entries.FindIndex(e => e.Item == (_list.CurrentItem ?? _list.StartingItem));
                snapshot = new(_entries.Select(e => e.Song).ToList(), Math.Max(0, index),
                    TimeSpan.FromTicks(Interlocked.Read(ref _lastPositionTicks)), WasPlaying: play);
            }
            Restore(snapshot);
        }

        // Raised on a background thread.
        private void List_CurrentItemChanged(MediaPlaybackList sender, CurrentMediaPlaybackItemChangedEventArgs args)
        {
            Song? song;
            lock (_lock)
            {
                if (sender != _list || _station != null)
                {
                    return; // A list that PlayNow or Clear already replaced, or one set aside for the radio.
                }
                // Swapping the playing item after a seek, the list reports passing states: no item at all for a moment,
                // or an item that a newer seek already replaced.
                if (args.NewItem == null ? _current is { Silent: true } : !_entries.Any(e => e.Item == args.NewItem))
                {
                    return;
                }
                var old = _entries.FirstOrDefault(e => e.Item == args.OldItem);
                // A stream that began part-way would begin there again, so the song gets a fresh one for next time.
                if (old?.Stream?.Offset > TimeSpan.Zero)
                {
                    if (old.Item != args.NewItem)
                    {
                        old = Replace(old, CreateEntry(old.Song));
                    }
                    else if (args.Reason == MediaPlaybackItemChangedReason.EndOfStream)
                    {
                        Reload(old, TimeSpan.Zero, silent: false); // Repeating a queue of one song.
                        return;
                    }
                }
                // Repeat one: when a song ends, the list moves on (and wraps after the last song); go back to it.
                // Only an ended song is repeated, so skipping with next/previous or picking a song still works.
                if (_repeatMode == RepeatMode.ONE && args.Reason == MediaPlaybackItemChangedReason.EndOfStream && old != null)
                {
                    sender.MoveTo((uint)sender.Items.IndexOf(old.Item));
                    return;
                }
                _current = _entries.FirstOrDefault(e => e.Item == args.NewItem);
                song = _current?.Song;
                if (_current is { Silent: true })
                {
                    _current.Silent = false;
                    // The effect starts anew with the item; the song keeps its level.
                    UpdateLevels();
                    return; // The same song after a seek: already announced and counted.
                }
                SetLevelled(_current);
                PlaybackLog.Write($"CurrentItem #{(_current == null ? -1 : _entries.IndexOf(_current))} ({args.Reason}), song {song?.Id}, start time {args.NewItem?.StartTime:mm\\:ss\\.f}, length {song?.Duration}s, type {song?.ContentType}, {(_current is { IsFile: true } ? "file on this device" : _current?.Binder == null ? "original file" : "stream chosen on open")}");
                // One that continues past the point where it counts was counted when it got there, maybe before a restart.
                Interlocked.Exchange(ref _playSubmitted,
                    _current is { Started: false } && CountsAsPlayed(_current.Song.Duration, _current.StartAt) ? 1 : 0);
                if (_current != null)
                {
                    _current.Started = true;
                }
                // A restored or recovered song continues part-way in; that is where it resumes if it gets stuck again.
                Interlocked.Exchange(ref _lastPositionTicks, _current?.StartAt.Ticks ?? 0);
            }
            Raise(CurrentSongChanged, song);
            ApplyResumePosition(); // In case the song opened before it became current.
            if (song != null && Volatile.Read(ref _announceWhenPlaying) == 0)
            {
                _ = TryScrobble(song, submission: false);
            }
        }

        /// <summary>
        /// Records the play on the server once the song has played for half its length or 4 minutes,
        /// whichever comes first (the usual scrobbling rule). OpenSubsonic servers do not count
        /// the stream endpoint as a play, so this is what increments play counts.
        /// </summary>
        private async void PlaybackSession_PositionChanged(MediaPlaybackSession sender, object args)
        {
            if (CurrentStation != null)
            {
                return; // Nothing to resume or scrobble on the radio.
            }
            ApplyResumePosition();
            if (sender.PlaybackState == MediaPlaybackState.Playing && sender.Position > TimeSpan.Zero)
            {
                Interlocked.Exchange(ref _lastPositionTicks, Position.Ticks);
            }
            var song = CurrentSong;
            if (song == null || Volatile.Read(ref _playSubmitted) == 1)
            {
                return;
            }
            double durationSeconds = song.Duration > 0 ? song.Duration : sender.NaturalDuration.TotalSeconds;
            if (durationSeconds <= 0)
            {
                return;
            }
            if (CountsAsPlayed(durationSeconds, Position) && Interlocked.Exchange(ref _playSubmitted, 1) == 0)
            {
                await TryScrobble(song, submission: true);
            }
        }

        private static bool CountsAsPlayed(double durationSeconds, TimeSpan position) =>
            position.TotalSeconds >= (durationSeconds > 0 ? Math.Min(durationSeconds / 2, 240) : 240);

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

        /// <summary>
        /// Seeks a restored song to where it was, once it can be: a file on this device when it has opened, and a stream
        /// when it has played for a moment (see <see cref="ResumeDelay"/>).
        /// </summary>
        private void ApplyResumePosition()
        {
            TimeSpan position;
            lock (_lock)
            {
                if (_resumeAt is not var (item, at) || _list.CurrentItem != item
                    || MediaPlayer.PlaybackSession.NaturalDuration <= TimeSpan.Zero)
                {
                    return;
                }
                var session = MediaPlayer.PlaybackSession;
                if (item == _silentItem && (session.PlaybackState != MediaPlaybackState.Playing
                    || session.Position < ResumeDelay * (1 << _automaticRecoveries)))
                {
                    return;
                }
                _resumeAt = null;
                position = at;
            }
            PlaybackLog.Write($"Resume at {position:mm\\:ss\\.f}");
            Interlocked.Exchange(ref _lastPositionTicks, position.Ticks);
            MediaPlayer.PlaybackSession.Position = position;
        }

        /// <summary>
        /// Call with the lock held. <paramref name="asIs"/> plays the original file whatever the bitrate limit is.
        /// </summary>
        private Entry CreateEntry(Song song, TimeSpan startAt = default, bool isReload = false, bool asIs = false)
        {
            var file = FindFile(song);
            var entry = new Entry(song) { StartAt = startAt, IsReload = isReload, Silent = isReload, IsFile = file != null };
            if (file != null)
            {
                var uri = GetFileUri(file.Path);
                entry.Stream = new SongStream(uri, Transcoded: false, file.Codec, TimeSpan.Zero, CanStartAt: true);
                entry.Item = CreatePlaybackItem(song, MediaSource.CreateFromUri(uri));
                if (startAt > TimeSpan.Zero)
                {
                    ResumeAt(entry, startAt);
                }
                return entry;
            }
            if (asIs || SubsonicApiHelper.GetLimit(song, song.Server.MaxBitRate) == 0)
            {
                // Media Foundation's own HTTP reader, given the address directly. Wrapping the stream in
                // RandomAccessStreamReference.CreateFromUri (to pass the content type) broke after seeks: 20-30 seconds
                // later, decoding failed (DecodeError 0x80070057), on FLAC and MP3 alike. Giving the address through a
                // MediaBinder broke seeking too: the position froze. Both showed in the playback log on real servers.
                entry.Stream = SongStream.Original(song);
                entry.Item = CreatePlaybackItem(song, MediaSource.CreateFromUri(song.StreamUri));
                if (startAt > TimeSpan.Zero)
                {
                    ResumeAt(entry, startAt);
                }
                return entry;
            }
            // Which stream to play takes a request to the server, so it is only asked once Windows is about to open the
            // song: only for songs about to play.
            entry.Binder = new MediaBinder();
            entry.Binder.Binding += (_, args) => Bind(entry, args);
            entry.Item = CreatePlaybackItem(song, MediaSource.CreateFromMediaBinder(entry.Binder));
            return entry;
        }

        /// <summary>
        /// A server's bitrate limit changed: queued songs are set up again with it. The playing one stays as it is.
        /// </summary>
        public void ApplyQuality() => SetUpAgain(_ => true);

        /// <summary>Plays songs from their files where <paramref name="files"/> has them.</summary>
        public void UseFiles(SongStore files)
        {
            _files = files;
            // Queued songs that got a file use it, and ones that lost theirs are streamed.
            files.FilesChanged += (_, songs) => SetUpAgain(e => songs.Contains(SongStore.Key(e.Song)));
        }

        /// <summary>Queued songs get new playback items. The playing one stays as it is.</summary>
        private void SetUpAgain(Func<Entry, bool> which)
        {
            lock (_lock)
            {
                // Right after a new queue started, or a song ended, _current isn't up to date yet.
                var playing = _list.CurrentItem ?? _list.StartingItem;
                foreach (var entry in _entries.Where(e => e != _current && e.Item != playing && which(e)).ToList())
                {
                    Replace(entry, CreateEntry(entry.Song));
                }
            }
        }

        // When the server is away, or its stream just failed, a file of lower quality is better than nothing.
        private SongFile? FindFile(Song song) => _files?.Find(song, anyQuality: !song.Server.Enabled || _automaticRecoveries > 0);

        /// <summary>The address Windows' player takes for a file in the app's own folder.</summary>
        private static Uri GetFileUri(string path)
        {
            string folder = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
            // Escaped: a song's title can have characters that mean something in an address, such as # and %.
            var parts = System.IO.Path.GetRelativePath(folder, path).Split('\\').Select(Uri.EscapeDataString);
            return new Uri($"ms-appdata:///local/{string.Join('/', parts)}");
        }

        // Raised on a background thread.
        private async void Bind(Entry entry, MediaBindingEventArgs args)
        {
            var deferral = args.GetDeferral();
            try
            {
                SongStream stream;
                try
                {
                    stream = await SubsonicApiHelper.GetStream(entry.Song, entry.StartAt, _allowOpus);
                }
                catch (Exception ex)
                {
                    PlaybackLog.Write($"Choosing a stream for song {entry.Song.Id} failed: {ex.Message}");
                    stream = SongStream.Original(entry.Song);
                }
                lock (_lock)
                {
                    entry.Stream = stream;
                    if (!stream.Transcoded && entry.StartAt > TimeSpan.Zero)
                    {
                        ResumeAt(entry, entry.StartAt);
                        UpdateMute();
                    }
                }
                PlaybackLog.Write($"Stream for song {entry.Song.Id}: {(stream.Transcoded ? stream.Codec : "original")}, "
                    + $"limit {entry.Song.Server.MaxBitRate} kbps, from {stream.Offset:mm\\:ss}");
                args.SetUri(stream.Uri);
            }
            finally
            {
                deferral.Complete();
            }
        }

        /// <summary>Puts another entry in an entry's place in the queue. Call with the lock held, not for the playing one.</summary>
        private Entry Replace(Entry old, Entry entry)
        {
            int index = _entries.IndexOf(old);
            _entries[index] = entry;
            _list.Items.Insert(index + 1, entry.Item);
            _list.Items.RemoveAt(index);
            return entry;
        }

        /// <summary>
        /// Plays the current song from <paramref name="from"/> with a new item, keeping playing or paused, for songs
        /// Windows can't seek (see <see cref="Entry.SeeksByReload"/>). Call with the lock held.
        /// </summary>
        private void Reload(Entry old, TimeSpan from, bool silent = true)
        {
            int index = _entries.IndexOf(old);
            if (index < 0)
            {
                return;
            }
            _resumeAt = null;
            _silentItem = null;
            // An original file that came through a binder is now given to Windows directly, which can seek it.
            var entry = CreateEntry(old.Song, from, isReload: true, asIs: old.Stream is { Transcoded: false });
            entry.Silent = silent;
            _stalledSince = null;
            Interlocked.Exchange(ref _lastPositionTicks, from.Ticks);
            _entries[index] = entry;
            _current = entry;
            if (_levelled == old)
            {
                _levelled = entry;
            }
            UpdateMute();
            // Move on to the new item before removing the old one, so the list never skips to another song.
            _list.Items.Insert(index + 1, entry.Item);
            _list.MoveTo((uint)index + 1);
            _list.Items.RemoveAt(index);
        }

        /// <summary>A seek from Windows' media controls, which count from the start of the stream.</summary>
        private void CommandManager_PositionReceived(MediaPlaybackCommandManager sender,
            MediaPlaybackCommandManagerPositionReceivedEventArgs args)
        {
            TimeSpan offset;
            lock (_lock)
            {
                if (_station != null)
                {
                    args.Handled = true;
                    return;
                }
                if (_current is not { SeeksByReload: true })
                {
                    return; // Windows seeks original files itself.
                }
                offset = _current.Stream?.Offset ?? _current.StartAt;
            }
            args.Handled = true;
            var position = offset + args.Position;
            OnUiThread(() => Position = position);
        }

        private static MediaPlaybackItem CreatePlaybackItem(Song song, MediaSource mediaSource)
        {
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

        private void Raise(EventHandler? handler) => OnUiThread(() => handler?.Invoke(this, EventArgs.Empty));

        private void Raise(EventHandler<Song?>? handler, Song? song) => OnUiThread(() => handler?.Invoke(this, song));

        private void OnUiThread(Action action)
        {
            if (_dispatcher.HasThreadAccess)
            {
                action();
            }
            else
            {
                _dispatcher.TryEnqueue(() => action());
            }
        }
    }
}
