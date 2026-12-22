using FakeSubsonic;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;
using WinSonic.ViewModels;

namespace WinSonic.Model.Tests;

/// <summary>Evening out how loud songs are, down to the samples that go to the speakers.</summary>
public sealed class ReplayGainTests
{
    private const int Rate = 48000;

    private static readonly Server Server = new("Test", "http://localhost", "test", "test");

    private static Song Song(string album, double? track, double? albumGain, double? fallback = null) => new(new Child
    {
        Id = "1", Title = "Song", AlbumId = album, ReplayGain = new() { TrackGain = track, AlbumGain = albumGain, FallbackGain = fallback },
    }, Server);

    private static double Decibels(double factor) => 20 * Math.Log10(factor);

    [Fact]
    public void Auto_keeps_an_album_together_and_evens_out_a_mixed_queue()
    {
        var song = Song("a", -8, -5);
        Song sameAlbum = Song("a", -3, -5), other = Song("b", -3, -4);

        Assert.Equal(-5, Decibels(Loudness.GetFactor(ReplayGainMode.Auto, song, other, sameAlbum)), 0.001);
        Assert.Equal(-5, Decibels(Loudness.GetFactor(ReplayGainMode.Auto, song, sameAlbum, null)), 0.001);
        Assert.Equal(-8, Decibels(Loudness.GetFactor(ReplayGainMode.Auto, song, other, other)), 0.001);
        // Songs whose album isn't known aren't one album.
        Assert.Equal(-8, Decibels(Loudness.GetFactor(ReplayGainMode.Auto, Song("", -8, -5), Song("", 0, 0))), 0.001);
        Assert.Equal(1, Loudness.GetFactor(ReplayGainMode.Off, song, sameAlbum, sameAlbum));
    }

    [Fact]
    public void Songs_with_missing_or_absurd_values_still_play_at_a_sensible_level()
    {
        Assert.Equal(-5, Decibels(Loudness.GetFactor(ReplayGainMode.Track, Song("a", null, -5, -7))), 0.001);
        Assert.Equal(-8, Decibels(Loudness.GetFactor(ReplayGainMode.Album, Song("a", -8, null, -7))), 0.001);
        Assert.Equal(-7, Decibels(Loudness.GetFactor(ReplayGainMode.Track, Song("a", null, null, -7))), 0.001);
        Assert.Equal(1, Loudness.GetFactor(ReplayGainMode.Track, Song("a", null, null)));
        Assert.Equal(20, Decibels(Loudness.GetFactor(ReplayGainMode.Track, Song("a", 64, null))), 0.001); // A nearly silent song.
    }

    [Fact]
    public async Task Values_from_the_server_survive_a_restart()
    {
        using var fake = FakeSubsonicServer.WithSongs(1);
        fake.Songs[0] = fake.Songs[0] with { TrackGain = -8.5, AlbumGain = -6 };
        var server = new Server("Test", fake.Address, fake.Username, fake.Password);
        var song = Assert.Single(await SubsonicApiHelper.GetAllSongs(server));
        string folder = Path.Combine(Path.GetTempPath(), "WinSonicTests-" + Guid.NewGuid().ToString("N"));
        Song restored;
        try
        {
            await new QueueMemory(folder).Save(new([song], 0, TimeSpan.Zero), send: false);
            restored = Assert.Single((await new QueueMemory(folder).Load([server], [], TimeSpan.FromSeconds(10)))!.Songs);
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }

        Assert.Equal((-8.5, -6.0, null, song.AlbumId), (restored.TrackGain, restored.AlbumGain, restored.FallbackGain, restored.AlbumId));
        Assert.False(string.IsNullOrEmpty(song.AlbumId));
    }

    [Fact]
    public void The_mode_is_remembered_and_settings_from_before_it_still_load()
    {
        var settings = new PlayerSettingGroup();
        settings.Load(new() { ["volume"] = "1" });
        Assert.Equal(ReplayGainMode.Off, settings.ReplayGain);

        settings.ReplayGain = ReplayGainMode.Auto;
        var loaded = new PlayerSettingGroup();
        loaded.Load(settings.ToData());
        Assert.Equal(ReplayGainMode.Auto, loaded.ReplayGain);
    }

    /// <summary>Sends 0.1 seconds at a constant level through, and returns what came out.</summary>
    private static float[] Send(GainProcessor processor, double start, GainLevels levels, float level = 0.1f)
    {
        var samples = new float[Rate / 10 * 2];
        Array.Fill(samples, level);
        processor.Process(samples, start, levels);
        return samples;
    }

    [Theory]
    [InlineData(0.5, 2)]
    [InlineData(2, 0.5)]
    public void The_next_song_has_its_own_level_from_its_start_without_a_loud_moment(double current, double next)
    {
        var processor = new GainProcessor(2, Rate);
        var levels = new GainLevels(1, current, next);
        Assert.All(Send(processor, 0, levels), s => Assert.Equal(0.1 * current, s, 0.0001));

        processor.Discard(levels);
        // The songs meet somewhere in here: nothing may be louder than the quieter of the two, once faded.
        Assert.All(Send(processor, 0.1, levels).Skip(Rate / 50 * 2), s => Assert.InRange(s, 0, 0.1 * 0.5 + 0.0001));
        Send(processor, 0.2, levels);
        // Windows still reports the first song, and then the second one, which is followed by a third.
        Assert.All(Send(processor, 0.3, levels), s => Assert.Equal(0.1 * next, s, 0.0001));
        Assert.All(Send(processor, 0.4, new(2, next, 1)), s => Assert.Equal(0.1 * next, s, 0.0001));
    }

    [Fact]
    public void Seeking_back_from_the_end_of_a_song_keeps_that_songs_level()
    {
        var processor = new GainProcessor(2, Rate);
        var levels = new GainLevels(1, 0.5, 2);
        Send(processor, 60, levels);
        processor.Discard(levels);
        Send(processor, 60.1, levels);
        Send(processor, 60.2, levels);

        processor.Discard(levels);
        Send(processor, 10, levels);

        Assert.All(Send(processor, 10.1, levels), s => Assert.Equal(0.05, s, 0.0001));
    }

    [Fact]
    public void A_next_song_that_loads_slowly_does_not_get_the_level_of_the_one_after_it()
    {
        var processor = new GainProcessor(2, Rate);
        Send(processor, 0, new(1, 0.5, 2));
        processor.Discard(new(1, 0.5, 2));

        Send(processor, 0.1, new(2, 2, 0.25));

        Assert.All(Send(processor, 0.2, new(2, 2, 0.25)), s => Assert.Equal(0.2, s, 0.0001));
    }

    [Fact]
    public void Boosting_past_full_level_turns_peaks_down_instead_of_cutting_them_off()
    {
        var processor = new GainProcessor(2, Rate);
        var levels = new GainLevels(1, 4, null);
        var samples = new float[Rate * 2];
        for (int i = 0; i < Rate; i++)
        {
            double level = i / (Rate / 4) % 2 == 0 ? 0.1 : 0.8; // Quiet and loud quarters of a second.
            samples[i * 2] = samples[i * 2 + 1] = (float)(level * Math.Sin(2 * Math.PI * 440 * i / Rate));
        }

        processor.Process(samples, 0, levels);

        Assert.InRange(samples.Max(Math.Abs), 0.9, 1);
        Assert.Equal(0.4, samples.Take(Rate / 5 * 2).Max(), 0.01); // The quiet part gets the full boost.
        // Cut-off peaks would show as many samples in a row at the same level.
        Assert.DoesNotContain(Enumerable.Range(1, Rate - 4), i => Math.Abs(samples[i * 2]) > 0.98
            && samples[i * 2] == samples[i * 2 + 2] && samples[i * 2] == samples[i * 2 + 4]);
    }

    [Fact]
    public void Songs_without_a_change_are_left_exactly_as_they_are()
    {
        var processor = new GainProcessor(2, Rate);
        Assert.All(Send(processor, 0, GainLevels.Unchanged, 1.2f), s => Assert.Equal(1.2f, s));
    }
}
