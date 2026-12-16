using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Persistence;
using WinSonic.ViewModels;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages;

/// <summary>
/// Every song on the active servers.
/// </summary>
public sealed partial class SongsPage : Page
{
    private readonly RoamingSettings roamingSettings = App.Current.RoamingSettings;
    public SongListViewModel ViewModel { get; } = new(App.Current.Player);
    private bool initialized = false;
    private string? id = null;

    public SongsPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
        GridTable.Columns = [
            SongColumns.Title(4),
            SongColumns.Artist(2),
            SongColumns.Album(3),
            SongColumns.Time(),
        ];
        GridTable.Highlight = item => ((Song)item).IsFavourite;
        ViewModel.SongChanged += (_, song) => GridTable.Refresh(song);
        roamingSettings.ServerSettings.ServerChanged += ServerSettings_ServerChanged;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        id = e.Parameter as string;
    }

    private async void ServerSettings_ServerChanged(Model.Server server, Model.Settings.ServerSettingGroup.ServerOperation operation)
    {
        await RefreshSongs();
        initialized = true;
    }

    private CommandBarFlyout GridTable_RowRightTapped(object sender, Control.RowEvent e)
    {
        return SongCommandBarFlyout.Create(ViewModel, (Song)e.Item, this);
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        if (!initialized)
        {
            await RefreshSongs();
            initialized = true;
        }
        RefreshButton.IsEnabled = true;
        if (id != null)
        {
            SelectSong(id);
        }
    }

    private void GridTable_RowDoubleTapped(object sender, Control.RowEvent e)
    {
        ViewModel.PlayCommand.Execute((Song)e.Item);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshSongs();
    }

    private async Task RefreshSongs()
    {
        RefreshButton.IsEnabled = false;
        List<Song> songs = [];
        foreach (var server in roamingSettings.ServerSettings.ActiveServers)
        {
            songs.AddRange(await SubsonicApiHelper.GetAllSongs(server));
        }
        ViewModel.Load(songs);
        RefreshButton.IsEnabled = true;
    }

    /// <summary>Selects a song (e.g. a search result), showing all songs if the filter hides it.</summary>
    public void SelectSong(string id)
    {
        ViewModel.FavouritesOnly = false;
        FavouritesFilterCheckBox.IsChecked = false;
        GridTable.SelectedItem = ViewModel.Songs.FirstOrDefault(song => song.Id == id);
    }

    private void FavouritesFilterCheckBox_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.FavouritesOnly = FavouritesFilterCheckBox.IsChecked;
    }
}
