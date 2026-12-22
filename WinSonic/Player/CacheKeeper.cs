using Microsoft.UI.Dispatching;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinSonic.Model.Api;
using WinSonic.ViewModels;

namespace WinSonic.Player
{
    /// <summary>
    /// Fills the <see cref="SongStore"/>'s cache while music plays. The next song is fetched ahead, so it plays from
    /// the device. The playing one is fetched as well if it is being streamed, which takes a second transfer: Windows
    /// doesn't hand out what it streams. Used on the UI thread.
    /// </summary>
    public sealed class CacheKeeper
    {
        // Songs that are skipped sooner than this aren't fetched.
        private static readonly TimeSpan Delay = TimeSpan.FromSeconds(5);

        private readonly PlayerService _player;
        private readonly SongStore _songs;
        private readonly DispatcherQueueTimer _timer;
        private bool _working;

        public CacheKeeper(PlayerService player, SongStore songs)
        {
            _player = player;
            _songs = songs;
            _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Interval = Delay;
            _timer.IsRepeating = false;
            _timer.Tick += async (_, _) => await Fill();
            player.CurrentSongChanged += (_, song) =>
            {
                songs.SetPlaying(song);
                Restart();
            };
            player.QueueChanged += (_, _) => Restart();
            player.IsPlayingChanged += (_, _) =>
            {
                if (!_timer.IsRunning)
                {
                    _timer.Start();
                }
            };
        }

        private void Restart()
        {
            _timer.Stop();
            _timer.Start();
        }

        private async Task Fill()
        {
            // A paused queue, such as the one brought back at the start, may never be played.
            if (_working || !_player.IsPlaying)
            {
                return;
            }
            _working = true;
            try
            {
                HashSet<Song> tried = new(ReferenceEqualityComparer.Instance);
                // Looked up again after each song: the player may have moved on.
                while (_player.IsPlaying && Next(tried) is Song song)
                {
                    tried.Add(song);
                    await Task.Run(() => _songs.Cache(song));
                }
            }
            finally
            {
                _working = false;
            }
        }

        private Song? Next(HashSet<Song> tried)
        {
            var queue = _player.Queue;
            int current = _player.CurrentIndex;
            if (current < 0)
            {
                return null;
            }
            int next = current + 1 < queue.Count ? current + 1 : _player.RepeatMode == RepeatMode.ALL ? 0 : current;
            return !tried.Contains(queue[next]) ? queue[next]
                : !tried.Contains(queue[current]) ? queue[current]
                : null;
        }
    }
}
