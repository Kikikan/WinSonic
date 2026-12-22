namespace WinSonic.ViewModels;

/// <summary>The factors to play at.</summary>
/// <param name="Play">Counts the songs that started, to tell when <paramref name="Next"/> has become the current one.</param>
/// <param name="Current">For the song that is heard now.</param>
/// <param name="Next">For the song that follows when it ends, or null if none does.</param>
public sealed record GainLevels(int Play, double Current, double? Next)
{
    public static GainLevels Unchanged { get; } = new(0, 1, null);
}

/// <summary>
/// Changes the loudness of audio on its way to the speakers. Windows hands it over a second or more before it is heard,
/// so when one song runs into the next, the change can't wait for Windows to say that the next one started: the audio of
/// both is already through by then. What does come in time is the end of the song's stream (<see cref="Discard"/>).
/// </summary>
public sealed class GainProcessor(int channels, int sampleRate)
{
    // Once the stream has ended, this much of the song can still follow. It was 0.01 to 0.11 seconds in measurements with
    // WAV, FLAC, MP3 and AAC, and nothing says how much exactly.
    private const double Tail = 0.11;
    // Changes are spread over this time, as a sudden one clicks.
    private const double RampSeconds = 0.01;
    private const float Ceiling = 0.99f;
    private const double LimiterAttackSeconds = 0.005, LimiterReleaseSeconds = 0.2;

    private float? _factor;
    private double _end;
    private GainLevels? _atDiscard;
    // The next song's audio is coming through, while this one (by GainLevels.Play) is still the one heard.
    private int? _playedOut;
    private float _following;
    private double _holdUntil = double.NegativeInfinity;
    private float _held;
    private float _limit = 1;
    private float[] _limits = [];

    /// <summary>The stream ended or was left for another position; which one shows in the time of the next audio.</summary>
    public void Discard(GainLevels levels) => _atDiscard = levels;

    /// <param name="samples">The samples of all channels, interleaved. Changed in place.</param>
    /// <param name="start">Its time in seconds, which keeps counting from one song to the next.</param>
    public void Process(Span<float> samples, double start, GainLevels levels)
    {
        int frames = samples.Length / channels;
        if (_atDiscard is GainLevels then)
        {
            _atDiscard = null;
            _holdUntil = double.NegativeInfinity;
            bool isSeek = Math.Abs(start - _end) > 0.005;
            if (isSeek)
            {
                _playedOut = null; // Back in the song that is heard, if the next one had begun.
            }
            // After a slow connection, the next song may be the current one already.
            else if (then.Play == levels.Play && levels.Next is double next)
            {
                _playedOut = levels.Play;
                _following = (float)next;
                // Where exactly the songs meet isn't known, so the quieter factor applies to both until it's certain.
                if (_factor is float now && _following > now)
                {
                    _holdUntil = start + Tail;
                    _held = now;
                }
            }
        }
        if (_playedOut != levels.Play)
        {
            _playedOut = null;
        }
        _end = start + (double)frames / sampleRate;

        float target = _playedOut == null ? (float)levels.Current : _following;
        float factor = _factor ?? target;
        bool boosts = factor > 1 || target > 1;
        if (factor == 1 && target == 1 && _limit == 1)
        {
            _factor = 1;
            return; // Leave the audio exactly as it is.
        }
        int held = (int)Math.Clamp((_holdUntil - start) * sampleRate, 0, frames);
        float step = (float)(1 / (RampSeconds * sampleRate));
        float peak = 0;
        for (int i = 0; i < frames; i++)
        {
            float to = i < held ? _held : target;
            // In proportion to the factors, so that a large change takes as long as a small one.
            factor = factor < to ? Math.Min(to, factor + step * Math.Max(1, to)) : Math.Max(to, factor - step * Math.Max(1, factor));
            foreach (ref float sample in samples.Slice(i * channels, channels))
            {
                sample *= factor;
                peak = Math.Max(peak, Math.Abs(sample));
            }
        }
        _factor = factor;
        if (_limit < 1 || (boosts && peak > Ceiling))
        {
            Limit(samples, frames);
        }
    }

    /// <summary>
    /// Turns peaks that a boost pushed past what can be played down, instead of letting them be cut off, which distorts.
    /// </summary>
    private void Limit(Span<float> samples, int frames)
    {
        if (_limits.Length < frames)
        {
            _limits = new float[frames];
        }
        float attack = (float)(1 / (LimiterAttackSeconds * sampleRate)), release = (float)(1 / (LimiterReleaseSeconds * sampleRate));
        // Backwards, to be down in time for each peak. Down a moment early: following the wave up to its peak would flatten it.
        float limit = 1;
        int early = 0;
        for (int i = frames - 1; i >= 0; i--)
        {
            float peak = 0;
            foreach (float sample in samples.Slice(i * channels, channels))
            {
                peak = Math.Max(peak, Math.Abs(sample));
            }
            float needed = peak > Ceiling ? Ceiling / peak : 1;
            if (needed <= limit)
            {
                limit = needed;
                early = (int)(LimiterAttackSeconds * sampleRate);
            }
            else if (early > 0)
            {
                early--;
            }
            else
            {
                limit = Math.Min(limit + attack, needed);
            }
            _limits[i] = limit;
        }
        for (int i = 0; i < frames; i++)
        {
            _limit = Math.Min(_limits[i], _limit + release);
            foreach (ref float sample in samples.Slice(i * channels, channels))
            {
                sample *= _limit;
            }
        }
    }
}
