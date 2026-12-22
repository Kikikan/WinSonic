using System.Linq;
using Windows.Foundation.Collections;
using WinSonic.Model.Settings;
using WinSonic.ViewModels;

namespace WinSonic.Player
{
    /// <summary>ReplayGain: tells <see cref="GainEffect"/> how loud to play the current song and the one after it.</summary>
    public sealed partial class PlayerService
    {
        private ReplayGainMode _replayGain;
        private bool _hasGainEffect;
        // The song that plays, or is about to, and its factor. That stays the same while it plays: with Auto it depends on
        // the songs around it, and adding one shouldn't make the playing song louder or quieter.
        private Entry? _levelled;
        private double _level = 1;
        private int _plays;
        private (Entry Entry, double Level)? _nextLevel;

        /// <summary>How the loudness of songs is evened out. A change is heard after a second or two.</summary>
        public ReplayGainMode ReplayGain
        {
            get => _replayGain;
            set
            {
                if (_replayGain == value)
                {
                    return;
                }
                lock (_lock)
                {
                    _replayGain = value;
                    _nextLevel = null;
                    if (_levelled != null)
                    {
                        _level = GetLevel(_levelled);
                    }
                    UpdateLevels();
                }
                if (value != ReplayGainMode.Off && !_hasGainEffect)
                {
                    AddGainEffect();
                }
            }
        }

        /// <summary>
        /// Only added once it is needed, so playback without ReplayGain stays as it was. It then stays, doing nothing
        /// if ReplayGain is turned off again.
        /// </summary>
        private void AddGainEffect()
        {
            _hasGainEffect = true;
            // Optional: if Windows can't use it, songs play without it.
            MediaPlayer.AddAudioEffect(GainEffect.ClassId, effectOptional: true, new PropertySet());
            // Windows uses it from the next source on, so give it the queue again.
            if (CurrentStation == null && _attached != null && !_idle)
            {
                Restore(TakeSnapshot());
            }
        }

        /// <summary>Another song plays, or the same one again. Call with the lock held.</summary>
        private void SetLevelled(Entry? entry)
        {
            _level = entry == null ? 1 : _nextLevel is var (next, level) && next == entry ? level : GetLevel(entry);
            _levelled = entry;
            _plays++;
            UpdateLevels();
        }

        /// <summary>The queue around the playing song may have changed.</summary>
        private void UpdateLevels()
        {
            lock (_lock)
            {
                int index = _levelled == null ? -1 : _entries.IndexOf(_levelled);
                var next = index < 0 ? null
                    : index < _entries.Count - 1 ? _entries[index + 1]
                    : _repeatMode != RepeatMode.OFF ? _entries[0] : null;
                _nextLevel = next == null ? null : (next, GetLevel(next));
                // The radio has no ReplayGain values.
                GainEffect.Levels = _station != null ? new(_plays, 1, null) : new(_plays, _level, _nextLevel?.Level);
                UpdateMute(); // Depends on what plays, too.
            }
        }

        private double GetLevel(Entry entry)
        {
            int index = _entries.IndexOf(entry);
            return Loudness.GetFactor(_replayGain, entry.Song, _entries.ElementAtOrDefault(index - 1)?.Song,
                _entries.ElementAtOrDefault(index + 1)?.Song);
        }
    }
}
