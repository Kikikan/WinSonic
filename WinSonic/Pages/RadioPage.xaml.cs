using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.Persistence;
using WinSonic.Player;
using static WinSonic.Controls.MenuItems;

namespace WinSonic.Pages
{
    /// <summary>The internet radio stations of the servers, to play and to manage.</summary>
    public sealed partial class RadioPage : Page
    {
        private readonly RoamingSettings roamingSettings = App.Current.RoamingSettings;
        private readonly PlayerService player = App.Current.Player;
        private bool initialized;
        // Counts refreshes, so that an older one that answers late is dropped.
        private int refreshes;
        // The servers whose stations the user may add, change and delete.
        private List<Server> manageable = [];

        public RadioPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            StationGridTable.Columns = new List<GridTableColumn> {
                new GridTableColumn("", new GridLength(36, GridUnitType.Pixel), item => IsPlaying(item) ? SongTable.NowPlayingGlyph : null)
                {
                    IsIcon = true,
                    Sortable = false,
                    Description = item => IsPlaying(item) ? "Now playing" : null,
                },
                GridTableColumn.For<RadioStation>("Name", new GridLength(3, GridUnitType.Star), s => s.Name),
                GridTableColumn.For<RadioStation>("Homepage", new GridLength(3, GridUnitType.Star), s => s.HomePageUrl),
                GridTableColumn.For<RadioStation>("Server", new GridLength(2, GridUnitType.Star), s => s.Server.Name),
            };
            StationGridTable.IsCurrent = IsPlaying;
            roamingSettings.ServerSettings.ServerChanged += async (_, _) => await Refresh();
        }

        private bool IsPlaying(object item) => item is RadioStation station && player.CurrentStation is RadioStation current
            && current.Id == station.Id && current.Server.Address == station.Server.Address;

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            player.NowPlayingChanged -= Player_NowPlayingChanged;
            player.NowPlayingChanged += Player_NowPlayingChanged;
            if (!initialized)
            {
                initialized = true;
                await Refresh();
            }
            else
            {
                StationGridTable.RefreshRows();
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e) => player.NowPlayingChanged -= Player_NowPlayingChanged;

        private void Player_NowPlayingChanged(object? sender, EventArgs e) => StationGridTable.RefreshRows();

        private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await Refresh();

        private async Task Refresh()
        {
            int refresh = ++refreshes;
            var servers = roamingSettings.ServerSettings.ActiveServers;
            RefreshButton.IsEnabled = true;
            if (servers.Count == 0)
            {
                ShowManaging([]);
                StationGridTable.ItemsSource = new List<RadioStation>();
                StationGridTable.ShowMessage("No server is set up yet.", "Add a server", () => App.Current.Window?.OpenSettings());
                return;
            }
            RefreshButton.IsEnabled = false;
            StationGridTable.ShowLoading();
            List<RadioStation> stations = [];
            List<string> failures = [];
            List<Server> mayManage = [];
            foreach (var server in servers)
            {
                if (await SubsonicApiHelper.MayManageRadio(server))
                {
                    mayManage.Add(server);
                }
                try
                {
                    stations.AddRange(await SubsonicApiHelper.GetRadioStations(server));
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
            ShowManaging(mayManage);
            StationGridTable.ItemsSource = stations;
            if (failures.Count > 0 && stations.Count == 0)
            {
                StationGridTable.ShowMessage(string.Join("\n", failures), "Retry", async () => await Refresh());
                return;
            }
            StationGridTable.ClearMessage();
            if (failures.Count > 0)
            {
                App.Current.Window?.ShowNotice(string.Join("\n", failures));
            }
        }

        private void ShowManaging(List<Server> servers)
        {
            manageable = servers;
            AddButton.Visibility = servers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            StationGridTable.EmptyText = servers.Count > 0 ? "No radio stations yet. Add one with the + button." : "No radio stations yet.";
        }

        private void StationGridTable_RowDoubleTapped(object sender, RowEvent e) => player.PlayRadio((RadioStation)e.Item);

        private FlyoutBase StationGridTable_RowRightTapped(object sender, RowEvent e)
        {
            var station = (RadioStation)e.Item;
            var menu = new MenuFlyout();
            menu.Items.Add(Item("Play", PlayGlyph, () => player.PlayRadio(station)));
            if (station.HomePageUri is Uri homePage)
            {
                menu.Items.Add(Item("Open Homepage", "\uE774", async () => await Windows.System.Launcher.LaunchUriAsync(homePage)));
            }
            if (manageable.Contains(station.Server))
            {
                menu.Items.Add(Item("Edit", "\uE70F", async () => await Edit(station)));
                menu.Items.Add(Item("Delete", "\uE74D", async () => await Delete(station)));
            }
            return menu;
        }

        private async void AddButton_Click(object sender, RoutedEventArgs e) => await Edit(null);

        /// <summary>Changes a station, or adds one when <paramref name="station"/> is null.</summary>
        private async Task Edit(RadioStation? station)
        {
            if (await RadioStationDialog.ShowAsync(XamlRoot, station, manageable))
            {
                await Refresh();
            }
        }

        private async Task Delete(RadioStation station)
        {
            var dialog = DeleteConfirmationContentDialog.CreateDialog(XamlRoot);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
            try
            {
                await SubsonicApiHelper.DeleteRadioStation(station);
            }
            catch (Exception ex)
            {
                App.Current.Window?.ShowNotice(RadioStationDialog.DescribeError(ex), "Could not delete the station");
                return;
            }
            await Refresh();
        }
    }
}
