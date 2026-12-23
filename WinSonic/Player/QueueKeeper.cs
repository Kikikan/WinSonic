using Microsoft.UI.Dispatching;
using System;
using System.Threading.Tasks;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;
using WinSonic.ViewModels;

namespace WinSonic.Player
{
    /// <summary>
    /// Brings the queue back when the app starts, paused where it was, and saves it while the app runs: soon after a
    /// change, and now and then while a song plays. See <see cref="QueueMemory"/> for where it is saved.
    /// Used on the UI thread.
    /// </summary>
    public sealed class QueueKeeper
    {
        // How long the servers may take to answer, at start and on exit.
        private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(2);
        // How often the position in a playing song is sent to the server.
        private static readonly TimeSpan SendInterval = TimeSpan.FromMinutes(1);

        private readonly PlayerService _player;
        private readonly ServerSettingGroup _servers;
        private readonly QueueMemory _memory;
        // Changes often come several at a time, such as a new queue and its first song.
        private readonly DispatcherQueueTimer _changed;
        private readonly DispatcherQueueTimer _regular;
        private DateTime _lastSent;
        private bool _starting;
        // Nothing is saved before the old queue was read, so that isn't lost.
        private bool _started;

        /// <summary>The old queue was read and, if there was one, brought back.</summary>
        public bool IsLoaded { get; private set; }
        /// <summary><see cref="IsLoaded"/> became true, also when there was no queue or it couldn't be read.</summary>
        public event EventHandler? Loaded;

        public QueueKeeper(PlayerService player, ServerSettingGroup servers, string folder)
        {
            _player = player;
            _servers = servers;
            _memory = new(folder);
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            _changed = dispatcher.CreateTimer();
            _changed.Interval = TimeSpan.FromSeconds(1.5);
            _changed.IsRepeating = false;
            _changed.Tick += (_, _) => _ = Save(send: true);
            _regular = dispatcher.CreateTimer();
            _regular.Interval = TimeSpan.FromSeconds(10);
            _regular.Tick += (_, _) => _ = Save(send: DateTime.UtcNow - _lastSent >= SendInterval);
        }

        /// <summary>Brings the queue back, unless the user already started another one, and saves it from now on.</summary>
        public async Task Start()
        {
            if (_starting)
            {
                return;
            }
            _starting = true;
            try
            {
                var state = await _memory.Load(_servers.Servers, _servers.ActiveServers, LoadTimeout);
                if (state != null && _player.Queue.Count == 0)
                {
                    _player.Resume(state);
                }
            }
            finally
            {
                IsLoaded = true;
                Loaded?.Invoke(this, EventArgs.Empty);
            }
            _started = true;
            _player.QueueChanged += (_, _) => SaveSoon();
            _player.CurrentSongChanged += (_, _) => SaveSoon();
            _player.IsPlayingChanged += (_, _) => SaveSoon();
            _regular.Start();
            SaveSoon();
        }

        /// <summary>Saves the queue a last time and stops playback, before the app exits.</summary>
        public async Task Stop()
        {
            if (!_started)
            {
                return;
            }
            _started = false;
            _changed.Stop();
            _regular.Stop();
            var saving = _memory.Save(Current(), send: true);
            _player.MediaPlayer.Pause();
            // The files are written first; a slow server doesn't keep the app from closing.
            await Task.WhenAny(saving, Task.Delay(ExitTimeout));
        }

        private void SaveSoon()
        {
            if (_started)
            {
                _changed.Stop();
                _changed.Start();
            }
        }

        private Task Save(bool send)
        {
            if (!_started)
            {
                return Task.CompletedTask;
            }
            if (send)
            {
                _lastSent = DateTime.UtcNow;
            }
            return _memory.Save(Current(), send);
        }

        private PlayQueueState Current()
        {
            var queue = _player.TakeSnapshot();
            return new(queue.Songs, queue.CurrentIndex, queue.Position);
        }
    }
}
