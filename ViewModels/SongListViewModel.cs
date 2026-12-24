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
    private IReadOnlyList<Song> _all = [];

    /// <param name="queue">Where played and queued songs go.</param>
    public SongListViewModel(IPlayQueue queue)
    {
        _queue = queue;
    }

    /// <summary>The songs shown, after the favourites filter.</summary>
    [ObservableProperty]
    private IReadOnlyList<Song> _songs = [];

    /// <summary>Show only favourite songs.</summary>
    [ObservableProperty]
    private bool _favouritesOnly;

    /// <summary>Whether the server sent an average rating for any of the songs; many servers don't.</summary>
    [ObservableProperty]
    private bool _hasAverageRatings;

    /// <summary>What playing a song does: play just that song, or the whole shown list starting from it.</summary>
    public GridTableDoubleClickBehavior PlayBehavior { get; set; } = GridTableDoubleClickBehavior.LoadCurrent;

    /// <summary>Playing a song keeps the queue, whatever <see cref="PlayBehavior"/> says: for suggestions.</summary>
    public bool KeepQueue { get; set; }

    /// <summary>A song's details changed (e.g. it was favourited), so views can redraw it.</summary>
    public event EventHandler<Song>? SongChanged;

    public void Load(IEnumerable<Song> songs)
    {
        _all = [.. songs];
        HasAverageRatings = _all.Any(s => s.AverageRating != null);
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
        if (KeepQueue)
        {
            _queue.PlayInserted(song);
        }
        else if (PlayBehavior == GridTableDoubleClickBehavior.LoadAll)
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
    private Task ToggleFavourite(Song song) => Favourites.Toggle(song);

    /// <summary>
    /// Shows a song's new favourite state (see <see cref="Favourites.Changed"/>), whichever list it was changed in.
    /// The page calls this while it is shown.
    /// </summary>
    public void Apply(FavouriteChange change)
    {
        bool any = false;
        foreach (var song in _all.Where(change.IsFor))
        {
            song.IsFavourite = change.IsFavourite;
            SongChanged?.Invoke(this, song);
            any = true;
        }
        if (any && FavouritesOnly)
        {
            ApplyFilter(); // An unfavourited song leaves the favourites list.
        }
    }

    /// <summary>Shows a song's new rating (see <see cref="Ratings.Changed"/>). The page calls this while it is shown.</summary>
    public void Apply(RatingChange change)
    {
        foreach (var song in _all.Where(change.ApplyTo))
        {
            SongChanged?.Invoke(this, song);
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
