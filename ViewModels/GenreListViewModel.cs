using CommunityToolkit.Mvvm.ComponentModel;
using WinSonic.Model.Api;
using static WinSonic.Model.Settings.GenreSettingGroup;

namespace WinSonic.ViewModels;

/// <summary>The genres as the genres page shows them, in the chosen order.</summary>
public partial class GenreListViewModel : ObservableObject
{
    private IReadOnlyList<MusicGenre> _all = [];

    [ObservableProperty]
    private IReadOnlyList<MusicGenre> _genres = [];

    [ObservableProperty]
    private GenreOrder _order;

    public void Load(IEnumerable<MusicGenre> genres)
    {
        _all = [.. genres];
        Sort();
    }

    partial void OnOrderChanged(GenreOrder value) => Sort();

    private void Sort()
    {
        var byName = _all.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase);
        Genres = Order switch
        {
            GenreOrder.MostSongs => [.. _all.OrderByDescending(g => g.SongCount).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)],
            GenreOrder.MostAlbums => [.. _all.OrderByDescending(g => g.AlbumCount).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)],
            _ => [.. byName],
        };
    }
}
