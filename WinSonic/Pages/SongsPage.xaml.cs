using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Persistence;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages;

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class SongsPage : Page
{
    private bool IsFiltered() => FavouritesFilterCheckBox.IsChecked;
    private readonly RoamingSettings roamingSettings = ((App)Application.Current).RoamingSettings;
    private readonly List<Song> songList = [];
    private readonly List<Song> shownSongs = [];
    private bool initialized = false;
    private const int SongPageSize = 500;
    private string? id = null;

    public SongsPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
        GridTable.Columns = [
            ("Title", new GridLength(4, GridUnitType.Star)),
            ("Artist", new GridLength(2, GridUnitType.Star)),
            ("Album", new GridLength(3, GridUnitType.Star)),
            ("Time", new GridLength(80, GridUnitType.Pixel))
            ];
        roamingSettings.ServerSettings.ServerChanged += ServerSettings_ServerChanged;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string id)
        {
            this.id = id;
        }
        else
        {
            this.id = null;
        }
    }

    private async void ServerSettings_ServerChanged(Model.Server server, Model.Settings.ServerSettingGroup.ServerOperation operation)
    {
        await RefreshSongs();
        initialized = true;
    }

    private CommandBarFlyout GridTable_RowRightTapped(object sender, Control.RowEvent e)
    {
        return SongCommandBarFlyout.Create(shownSongs, shownSongs[e.Index], GridTable, this, Model.Settings.BehaviorSettingGroup.GridTableDoubleClickBehavior.LoadCurrent);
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
            await SelectSong(id);
        }
    }

    private void GridTable_RowDoubleTapped(object sender, Control.RowEvent e)
    {
        SongCommandBarFlyout.PlayNow(new CommandBarFlyout(), shownSongs[e.Index], shownSongs, Model.Settings.BehaviorSettingGroup.GridTableDoubleClickBehavior.LoadCurrent);
    }

    private void ClearFilters()
    {
        FavouritesFilterCheckBox.IsChecked = false;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshSongs();
    }

    private async Task RefreshSongs()
    {
        RefreshButton.IsEnabled = false;
        songList.Clear();
        foreach (var server in roamingSettings.ServerSettings.ActiveServers)
        {
            // Page through search3 instead of asking for 9,999 songs at once, so libraries of any size load fully.
            int offset = 0;
            while (true)
            {
                var songs = (await SubsonicApiHelper.Search(server, songCount: SongPageSize, songOffset: offset, artistCount: 0, albumCount: 0)).Item1;
                songList.AddRange(songs);
                if (songs.Count < SongPageSize)
                {
                    break;
                }
                offset += songs.Count;
            }
        }
        Refresh();
        RefreshButton.IsEnabled = true;
    }

    private void Refresh()
    {
        shownSongs.Clear();
        GridTable.Clear();
        foreach (var song in songList)
        {
            if (!FavouritesFilterCheckBox.IsChecked || song.IsFavourite)
            {
                TimeSpan duration = TimeSpan.FromSeconds(song.Duration);
                Dictionary<string, string?> dic = new()
                {
                    ["Title"] = song.Title,
                    ["Artist"] = song.Artist,
                    ["Album"] = song.Album,
                    ["Time"] = string.Format("{0:D1}:{1:D2}", duration.Minutes, duration.Seconds),
                };
                GridTable.AddRow(dic, song.IsFavourite);
                shownSongs.Add(song);
            }
        }
        GridTable.ShowContent();
    }

    public async Task SelectSong(string id)
    {
        if (IsFiltered())
        {
            ClearFilters();
            await RefreshSongs();
        }
        for (int index = 0; index < shownSongs.Count; index++)
        {
            if (shownSongs[index].Id == id)
            {
                GridTable.SelectedIndex = index;
                break;
            }
        }
    }

    private void FavouritesFilterCheckBox_Click(object sender, RoutedEventArgs e)
    {
        Refresh();
    }
}
