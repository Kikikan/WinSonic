using WinSonic.Model.Api;

namespace WinSonic.ViewModels;

/// <summary>
/// Favouriting a song, from wherever: a song list, a menu or a keyboard shortcut. Pages load their own copies
/// of a song, so <see cref="Changed"/> tells every list showing it.
/// </summary>
public static class Favourites
{
    /// <summary>A song was favourited or unfavourited: its id, server and new state.</summary>
    public static event EventHandler<FavouriteChange>? Changed;

    /// <summary>Stars or unstars a song on its server; returns whether it worked. Replaceable in tests.</summary>
    public static Func<Song, bool, Task<bool>> SetOnServer { get; set; } =
        (song, favourite) => SubsonicApiHelper.Star(song.Server, favourite, SubsonicApiHelper.StarType.Song, song.Id);

    /// <summary>Flips a song's favourite state on its server and, if that worked, everywhere it is shown.</summary>
    public static async Task<bool> Toggle(Song song)
    {
        bool favourite = !song.IsFavourite;
        if (!await SetOnServer(song, favourite))
        {
            return false;
        }
        song.IsFavourite = favourite;
        Changed?.Invoke(null, new FavouriteChange(song.Id, song.Server.Address, favourite));
        return true;
    }
}

public sealed record FavouriteChange(string SongId, string ServerAddress, bool IsFavourite)
{
    public bool IsFor(Song song) => song.Id == SongId && song.Server.Address == ServerAddress;
}
