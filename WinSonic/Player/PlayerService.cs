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

namespace WinSonic.Player
{
    public enum RepeatMode
    {
        OFF,
        ALL,
        ONE
    }

    /// <summary>
    /// Owns the play queue and playback. The queue's songs and their playback items are kept together in one list,
    /// so the song shown as playing is always the one Windows is playing. Pages and controls change the queue only
    /// through this class and follow it through <see cref="QueueChanged"/> and <see cref="CurrentSongChanged"/>,
    /// which are raised on the UI thread.
    /// </summary>
    public sealed class PlayerService : WinSonic.ViewModels.IPlayQueue
    {
        private sealed record Entry(Song Song, MediaPlaybackItem Item);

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

        public MediaPlayer MediaPlayer { get; } = new();

        /// <summary>The queue changed: songs were added, removed or replaced.</summary>
        public event EventHandler? QueueChanged;
        /// <summary>A different song (or the same one again, when repeating) started, or the queue emptied.</summary>
        public event EventHandler<Song?>? CurrentSongChanged;

        public PlayerService()
        {
            _list = CreateList();
            MediaPlayer.AudioCategory = MediaPlayerAudioCategory.Media;
            MediaPlayer.MediaEnded += (_, _) => { lock (_lock) { _idle = true; } };
            MediaPlayer.PlaybackSession.PositionChanged += PlaybackSession_PositionChanged;
            var smtc = MediaPlayer.SystemMediaTransportControls;
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = true;
            smtc.IsPauseEnabled = true;
            smtc.IsNextEnabled = true;
            smtc.IsPreviousEnabled = true;
        }

        public IReadOnlyList<Song> Queue
        {
            get { lock (_lock) { return [.. _entries.Select(e => e.Song)]; } }
        }

        public Song? CurrentSong
        {
            get { lock (_lock) { return _current?.Song; } }
        }

        /// <summary>Position of the current song in <see cref="Queue"/>, or -1.</summary>
        public int CurrentIndex
        {
            get { lock (_lock) { return _current == null ? -1 : _entries.IndexOf(_current); } }
        }

        public RepeatMode RepeatMode
        {
            get => _repeatMode;
            set
            {
                _repeatMode = value;
                // Repeat one also needs the list to wrap, so the last song can loop: see List_CurrentItemChanged.
                _list.AutoRepeatEnabled = value != RepeatMode.OFF;
            }
        }

        /// <summary>Replaces the queue with <paramref name="songs"/> and plays the one at <paramref name="startIndex"/>.</summary>
        public void PlayNow(IReadOnlyList<Song> songs, int startIndex = 0)
        {
            if (songs.Count == 0)
            {
                return;
            }
            lock (_lock)
            {
                // A fresh list instead of clearing the old one, which would make it report spurious item changes.
                _list = CreateList();
                _entries.Clear();
                foreach (var song in songs)
                {
                    var entry = new Entry(song, CreatePlaybackItem(song));
                    _entries.Add(entry);
                    _list.Items.Add(entry.Item);
                }
                _list.StartingItem = _entries[Math.Clamp(startIndex, 0, songs.Count - 1)].Item;
                _idle = false;
            }
            Attach();
            MediaPlayer.Play();
            Raise(QueueChanged);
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
                var entries = songs.Select(song => new Entry(song, CreatePlaybackItem(song))).ToList();
                for (int i = 0; i < entries.Count; i++)
                {
                    _entries.Insert(index + i, entries[i]);
                    _list.Items.Insert(index + i, entries[i].Item);
                }
                first = entries[0];
                startPlaying = _idle;
                _idle = false;
            }
            Attach();
            if (startPlaying)
            {
                _list.MoveTo((uint)_list.Items.IndexOf(first.Item));
                MediaPlayer.Play();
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
            Attach();
            _list.MoveTo((uint)index);
            MediaPlayer.Play();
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
                if (entry == _current)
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
            if (emptied)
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
            }
            MediaPlayer.Source = null;
            _attached = null;
            Raise(QueueChanged);
            Raise(CurrentSongChanged, null);
        }

        /// <summary>Makes the current list the player's source, unless it already is (re-setting it restarts playback).</summary>
        private void Attach()
        {
            if (_attached != _list)
            {
                MediaPlayer.Source = _list;
                _attached = _list;
            }
        }

        private MediaPlaybackList CreateList()
        {
            var list = new MediaPlaybackList { AutoRepeatEnabled = _repeatMode != RepeatMode.OFF };
            list.CurrentItemChanged += List_CurrentItemChanged;
            return list;
        }

        // Raised on a background thread.
        private void List_CurrentItemChanged(MediaPlaybackList sender, CurrentMediaPlaybackItemChangedEventArgs args)
        {
            Song? song;
            lock (_lock)
            {
                if (sender != _list)
                {
                    return; // A list that PlayNow or Clear already replaced.
                }
                // Repeat one: when a song ends, the list moves on (and wraps after the last song); go back to it.
                // Only an ended song is repeated, so skipping with next/previous or picking a song still works.
                if (_repeatMode == RepeatMode.ONE && args.Reason == MediaPlaybackItemChangedReason.EndOfStream
                    && args.OldItem != null && _entries.Any(e => e.Item == args.OldItem))
                {
                    sender.MoveTo((uint)sender.Items.IndexOf(args.OldItem));
                    return;
                }
                _current = _entries.FirstOrDefault(e => e.Item == args.NewItem);
                song = _current?.Song;
                Interlocked.Exchange(ref _playSubmitted, 0);
            }
            Raise(CurrentSongChanged, song);
            if (song != null)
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
            double threshold = Math.Min(durationSeconds / 2, 240);
            if (sender.Position.TotalSeconds >= threshold && Interlocked.Exchange(ref _playSubmitted, 1) == 0)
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
