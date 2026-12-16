using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSonic.Model.Api;
using static WinSonic.Model.Settings.BehaviorSettingGroup;

namespace WinSonic.ViewModels;

/// <summary>
/// A list of songs as the songs, album and playlist pages show it: what is shown, the favourites filter,
/// and what playing, queueing or favouriting a song does.
/// </summary>
public partial class SongListViewModel : ObservableObject
{
    private readonly IPlayQueue _queue;
    private readonly Func<Song, bool, Task<bool>> _setFavourite;
    private IReadOnlyList<Song> _all = [];

    /// <param name="queue">Where played and queued songs go.</param>
    /// <param name="setFavourite">Stars or unstars a song on its server; returns whether it worked.
    /// Defaults to the Subsonic star/unstar endpoints.</param>
    public SongListViewModel(IPlayQueue queue, Func<Song, bool, Task<bool>>? setFavourite = null)
    {
        _queue = queue;
        _setFavourite = setFavourite
            ?? ((song, favourite) => SubsonicApiHelper.Star(song.Server, favourite, SubsonicApiHelper.StarType.Song, song.Id));
    }

    /// <summary>The songs shown, after the favourites filter.</summary>
    [ObservableProperty]
    private IReadOnlyList<Song> _songs = [];

    /// <summary>Show only favourite songs.</summary>
    [ObservableProperty]
    private bool _favouritesOnly;

    /// <summary>What playing a song does: play just that song, or the whole shown list starting from it.</summary>
    public GridTableDoubleClickBehavior PlayBehavior { get; set; } = GridTableDoubleClickBehavior.LoadCurrent;

    /// <summary>A song's details changed (e.g. it was favourited), so views can redraw it.</summary>
    public event EventHandler<Song>? SongChanged;

    public void Load(IEnumerable<Song> songs)
    {
        _all = [.. songs];
        ApplyFilter();
    }

    partial void OnFavouritesOnlyChanged(bool value) => ApplyFilter();

    private void ApplyFilter()
    {
        Songs = FavouritesOnly ? [.. _all.Where(s => s.IsFavourite)] : _all;
    }

    [RelayCommand]
    private void Play(Song song)
    {
        if (PlayBehavior == GridTableDoubleClickBehavior.LoadAll)
        {
            // The songs as shown, so a filtered list plays only what the user sees.
            _queue.PlayNow(Songs, Math.Max(0, IndexOf(Songs, song)));
        }
        else
        {
            _queue.PlayNow([song]);
        }
    }

    [RelayCommand]
    private void PlayNext(Song song) => _queue.PlayNext([song]);

    [RelayCommand]
    private void Enqueue(Song song) => _queue.Enqueue([song]);

    [RelayCommand]
    private async Task ToggleFavourite(Song song)
    {
        if (await _setFavourite(song, !song.IsFavourite))
        {
            song.IsFavourite = !song.IsFavourite;
            SongChanged?.Invoke(this, song);
            if (FavouritesOnly)
            {
                ApplyFilter(); // An unfavourited song leaves the favourites list.
            }
        }
    }

    /// <summary>A song length as people read it: 3:05, or 1:15:00 from an hour up.</summary>
    public static string FormatDuration(int seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}"
            : $"{time.Minutes}:{time.Seconds:D2}";
    }

    // By reference: the same song can appear twice in a playlist, as two Song objects.
    private static int IndexOf(IReadOnlyList<Song> songs, Song song)
    {
        for (int i = 0; i < songs.Count; i++)
        {
            if (ReferenceEquals(songs[i], song))
            {
                return i;
            }
        }
        return -1;
    }
}
