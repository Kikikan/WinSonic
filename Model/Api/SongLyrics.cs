using System.Text;

namespace WinSonic.Model.Api
{
    /// <summary>A word or syllable of a line: from <paramref name="Start"/> on, the line's first <paramref name="EndIndex"/> characters have been sung.</summary>
    public sealed record LyricsWord(TimeSpan Start, int EndIndex);

    /// <summary>What one singer sings in a line. <paramref name="Words"/> is empty if only the line's time is known.</summary>
    public sealed record LyricsVoice(string Text, IReadOnlyList<LyricsWord> Words)
    {
        /// <summary>How many characters of <see cref="Text"/> have been sung at a position in the song.</summary>
        public int SungLength(TimeSpan position) =>
            Words.Count == 0 ? Text.Length : Words.LastOrDefault(w => w.Start <= position)?.EndIndex ?? 0;
    }

    /// <param name="Start">When the line starts, or null in unsynced lyrics.</param>
    /// <param name="End">When it ends, if the server knows exactly.</param>
    /// <param name="Voices">Usually one. With several, the lead singer comes first.</param>
    public sealed record LyricsLine(TimeSpan? Start, TimeSpan? End, IReadOnlyList<LyricsVoice> Voices)
    {
        public string Text => string.Join(" ", Voices.Select(v => v.Text));
    }

    /// <summary>The lyrics of a song, ready to show: times have the server's offset applied.</summary>
    public sealed class SongLyrics
    {
        public IReadOnlyList<LyricsLine> Lines { get; }

        /// <summary>Whether the lines have times, so they can follow the song.</summary>
        public bool Synced { get; }

        private SongLyrics(IReadOnlyList<LyricsLine> lines, bool synced)
        {
            Lines = lines;
            Synced = synced;
        }

        /// <summary>The last line that has started at a position in the song, or -1 before the first one.</summary>
        public int LineAt(TimeSpan position)
        {
            for (int i = Lines.Count - 1; i >= 0; i--)
            {
                if (Lines[i].Start <= position)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Whether a line is being sung. A line stays current until the next one starts, so short breaks don't flicker.
        /// Several can be current: lines that start together (e.g. a translation), or that go on after the next one starts.
        /// </summary>
        public bool IsCurrent(int line, TimeSpan position)
        {
            int last = LineAt(position);
            return last >= 0 && Lines[line].Start <= position
                && (Lines[line].Start == Lines[last].Start || Lines[line].End > position);
        }

        /// <summary>Lyrics without times, or null if the text is empty.</summary>
        internal static SongLyrics? FromText(string? text) => string.IsNullOrWhiteSpace(text)
            ? null
            : new([.. text.Trim().Split('\n').Select(line => new LyricsLine(null, null, [new(line.Trim(), [])]))], synced: false);

        /// <summary>
        /// The best of the lyrics a server has for a song: with word times, else with line times, else plain text.
        /// Null if there are none. Translations and pronunciations are not used.
        /// </summary>
        internal static SongLyrics? Best(IEnumerable<StructuredLyrics>? all) => (all ?? [])
            .Where(l => l.Kind is null or "" or "main")
            .Select(From)
            .Where(l => l.Lines.Any(line => line.Text.Trim() != ""))
            .OrderByDescending(l => l.Synced && l.Lines.Any(line => line.Voices.Any(v => v.Words.Count > 0)))
            .ThenByDescending(l => l.Synced)
            .FirstOrDefault();

        private static SongLyrics From(StructuredLyrics lyrics)
        {
            var source = lyrics.Line ?? [];
            if (!lyrics.Synced || source.Any(l => l.Start == null))
            {
                return new([.. source.Select(l => new LyricsLine(null, null, [new(l.Value ?? "", [])]))], synced: false);
            }
            var voices = (lyrics.CueLine ?? []).ToLookup(c => c.Index, c => new LyricsVoice(c.Value ?? "", Words(c, Time)));
            var lines = source.Select((l, i) => new LyricsLine(Time(l.Start!.Value), l.End is double end ? Time(end) : null,
                voices.Contains(i) ? [.. voices[i]] : [new(l.Value ?? "", [])]));
            return new([.. lines.OrderBy(l => l.Start)], synced: true);

            // A positive offset means that the lyrics appear sooner.
            TimeSpan Time(double milliseconds) => TimeSpan.FromMilliseconds(Math.Max(0, milliseconds - (lyrics.Offset ?? 0)));
        }

        /// <summary>The words of a line, whose positions the server counts in bytes of UTF-8 text.</summary>
        private static List<LyricsWord> Words(CueLine line, Func<double, TimeSpan> time)
        {
            byte[] text = Encoding.UTF8.GetBytes(line.Value ?? "");
            var cues = line.Cue ?? [];
            if (cues.Any(c => c.ByteEnd < 0 || c.ByteEnd >= text.Length))
            {
                return []; // The positions don't fit the text: show the line without word times.
            }
            return [.. cues.Select(c => new LyricsWord(time(c.Start), Encoding.UTF8.GetCharCount(text, 0, c.ByteEnd + 1)))];
        }
    }
}
