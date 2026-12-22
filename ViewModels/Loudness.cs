using WinSonic.Model.Api;
using WinSonic.Model.Settings;

namespace WinSonic.ViewModels;

/// <summary>How much louder or quieter to play a song, from the ReplayGain values its server sent.</summary>
public static class Loudness
{
    // Beyond this a value is a mistake, or the song is close to silent and would only get noisy.
    private const double MaxBoost = 20, MaxCut = -40;

    /// <summary>What to multiply the song's samples with; 1 if the server knows nothing about its loudness.</summary>
    /// <param name="previous">The song before it in the queue, if any.</param>
    /// <param name="next">The song after it in the queue, if any.</param>
    public static double GetFactor(ReplayGainMode mode, Song song, Song? previous = null, Song? next = null)
    {
        if (mode == ReplayGainMode.Off)
        {
            return 1;
        }
        bool byAlbum = mode == ReplayGainMode.Album
            || mode == ReplayGainMode.Auto && (IsSameAlbum(song, previous) || IsSameAlbum(song, next));
        // An approximate value beats none, which would leave the song much louder than the rest.
        double? decibels = byAlbum ? song.AlbumGain ?? song.TrackGain : song.TrackGain ?? song.AlbumGain;
        return Math.Pow(10, Math.Clamp(decibels ?? song.FallbackGain ?? 0, MaxCut, MaxBoost) / 20);
    }

    /// <summary>Whether the server sent anything to even the song out with.</summary>
    public static bool HasValues(Song song) => (song.TrackGain ?? song.AlbumGain ?? song.FallbackGain) != null;

    private static bool IsSameAlbum(Song song, Song? other) =>
        other != null && !string.IsNullOrEmpty(song.AlbumId) && song.AlbumId == other.AlbumId && song.Server == other.Server;
}
