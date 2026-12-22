using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using System;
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
        SongTable.Setup(GridTable, ViewModel, SongTable.Title(4), SongTable.Artist(2), SongTable.Album(3));
        UpdateEmptyText();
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

    private FlyoutBase GridTable_RowRightTapped(object sender, Control.RowEvent e)
    {
        return SongMenu.Create(ViewModel, (Song)e.Item, this);
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (!initialized)
        {
            await RefreshSongs();
            initialized = true;
        }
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
        try
        {
            var servers = roamingSettings.ServerSettings.ActiveServers.ToList();
            if (servers.Count == 0)
            {
                ViewModel.Load([]);
                GridTable.ShowMessage("No server is set up yet.", "Add a server", () => App.Current.Window?.OpenSettings());
                return;
            }
            GridTable.ShowLoading("Loading songs…");
            List<Song> songs = [];
            bool loading = true;
            foreach (var server in servers)
            {
                int before = songs.Count;
                // Progress reports arrive later, posted to the UI thread: ignore any that come after loading finished.
                var progress = new Progress<int>(loaded =>
                {
                    if (loading)
                    {
                        GridTable.ShowLoading($"Loading songs… {before + loaded:N0}");
                    }
                });
                // Off the UI thread: reading thousands of songs would make the app stutter.
                songs.AddRange(await Task.Run(() => SubsonicApiHelper.GetAllSongs(server, progress: progress)));
            }
            loading = false;
            ViewModel.Load(songs);
            GridTable.ClearMessage();
        }
        catch (Exception ex)
        {
            GridTable.ShowMessage(App.DescribeError(ex), "Retry", async () => await RefreshSongs());
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    /// <summary>Selects a song (e.g. a search result), showing all songs if the filter hides it.</summary>
    public void SelectSong(string id)
    {
        ViewModel.FavouritesOnly = false;
        FavouritesFilterCheckBox.IsChecked = false;
        UpdateEmptyText();
        GridTable.SelectedItem = ViewModel.Songs.FirstOrDefault(song => song.Id == id);
    }

    private void FavouritesFilterCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateEmptyText();
        ViewModel.FavouritesOnly = FavouritesFilterCheckBox.IsChecked;
    }

    private void UpdateEmptyText()
    {
        GridTable.EmptyText = FavouritesFilterCheckBox.IsChecked
            ? "No favourite songs yet. Click the heart next to a song to add it."
            : "There are no songs on your servers.";
    }
}
