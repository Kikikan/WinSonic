using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages.Details;
using WinSonic.Persistence;
using WinSonic.ViewModels;
using static WinSonic.Model.Settings.GenreSettingGroup;

namespace WinSonic.Pages
{
    /// <summary>The genres of the music on the active servers.</summary>
    public sealed partial class GenrePage : Page, IFlightPage
    {
        private readonly RoamingSettings roamingSettings = App.Current.RoamingSettings;
        public GenreListViewModel ViewModel { get; } = new();
        private bool initialized;
        // Counts refreshes, so that an older one that answers late is dropped.
        private int refreshes;
        private Action? messageAction;
        private object? opened;

        public GenrePage()
        {
            ViewModel.Order = roamingSettings.GenreSettings.OrderBy;
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            NameRadioItem.IsChecked = ViewModel.Order == GenreOrder.Name;
            SongsRadioItem.IsChecked = ViewModel.Order == GenreOrder.MostSongs;
            AlbumsRadioItem.IsChecked = ViewModel.Order == GenreOrder.MostAlbums;
            roamingSettings.ServerSettings.ServerChanged += async (_, _) => await Refresh();
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (!initialized)
            {
                initialized = true;
                await Refresh();
            }
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await Refresh();

        private async Task Refresh()
        {
            int refresh = ++refreshes;
            var servers = roamingSettings.ServerSettings.ActiveServers.ToList();
            RefreshButton.IsEnabled = true;
            if (servers.Count == 0)
            {
                ViewModel.Load([]);
                ShowMessage("No server is set up yet.", "Add a server", () => App.Current.Window?.OpenSettings());
                return;
            }
            RefreshButton.IsEnabled = false;
            ViewModel.Load([]);
            ShowLoading();
            List<(Model.Server, Genre)> genres = [];
            List<string> failures = [];
            foreach (var server in servers)
            {
                try
                {
                    genres.AddRange((await SubsonicApiHelper.GetGenres(server)).Select(g => (server, g)));
                }
                catch (Exception ex)
                {
                    failures.Add($"{server.Name}: {App.DescribeError(ex)}");
                }
            }
            if (refresh != refreshes)
            {
                return;
            }
            RefreshButton.IsEnabled = true;
            ViewModel.Load(MusicGenre.Merge(genres));
            if (failures.Count > 0 && ViewModel.Genres.Count == 0)
            {
                ShowMessage(string.Join("\n", failures), "Retry", async () => await Refresh());
                return;
            }
            if (ViewModel.Genres.Count == 0)
            {
                ShowMessage("There are no genres on your servers.");
            }
            else
            {
                MessagePanel.Visibility = Visibility.Collapsed;
            }
            if (failures.Count > 0)
            {
                App.Current.Window?.ShowNotice(string.Join("\n", failures));
            }
        }

        private void ShowLoading()
        {
            ShowMessage("Loading genres…");
            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
        }

        private void ShowMessage(string text, string? actionLabel = null, Action? action = null)
        {
            LoadingRing.IsActive = false;
            LoadingRing.Visibility = Visibility.Collapsed;
            MessageText.Text = text;
            messageAction = action;
            MessageButton.Content = actionLabel;
            MessageButton.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
            MessagePanel.Visibility = Visibility.Visible;
        }

        private void MessageButton_Click(object sender, RoutedEventArgs e) => messageAction?.Invoke();

        private void RadioItem_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Order = SongsRadioItem.IsChecked ? GenreOrder.MostSongs
                : AlbumsRadioItem.IsChecked ? GenreOrder.MostAlbums
                : GenreOrder.Name;
            roamingSettings.GenreSettings.OrderBy = ViewModel.Order;
            roamingSettings.SaveSetting(roamingSettings.GenreSettings);
        }

        private void GenreGridView_ItemClick(object sender, ItemClickEventArgs e)
        {
            opened = e.ClickedItem;
            App.Current.Window?.OpenItem(typeof(GenreDetailPage), opened);
        }

        /// <summary>The tile of the last genre that was opened, which turns into the header of the genre's page.</summary>
        AlbumsView? IFlightPage.GetView(Type other) => opened != null
            && AlbumFlight.Find<Grid>(GenreGridView.ContainerFromItem(opened), "Tile") is Grid tile
            && AlbumFlight.Find<StackPanel>(tile, "Info") is StackPanel info
            && AlbumFlight.Find<TextBlock>(info, "NameText") is TextBlock name
            && AlbumFlight.Find<TextBlock>(info, "SummaryText") is TextBlock summary
                ? new(GenreGridView, [new(opened, null, 0, null, info, name, summary, [tile], Card: tile)], [HeaderText]) // Where the genre's name comes from.
                : null;

        private void Tile_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: MusicGenre genre } tile)
            {
                SongCollectionMenu.Create(genre)
                    .ShowAt(tile, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(tile) });
            }
        }
    }
}
