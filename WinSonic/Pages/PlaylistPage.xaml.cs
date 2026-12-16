using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.Pages.Details;
using WinSonic.Persistence;
using WinSonic.ViewModel;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class PlaylistPage : Page
    {
        private readonly RoamingSettings roamingSettings = ((App)Application.Current).RoamingSettings;
        private bool initialized = false;
        private readonly List<Playlist> playlists = [];
        private readonly Dictionary<Playlist, Server> playlistServerMap = [];
        public PlaylistPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            PlaylistGridTable.Columns = [
                GridTableColumn.For<Playlist>("Name", new GridLength(4, GridUnitType.Star), p => p.Name),
                GridTableColumn.For<Playlist>("Description", new GridLength(3, GridUnitType.Star), p => p.Comment),
                GridTableColumn.For<Playlist>("Owner", new GridLength(2, GridUnitType.Star), p => p.Owner),
                GridTableColumn.For<Playlist>("Tracks", new GridLength(80, GridUnitType.Pixel), p => p.SongCount.ToString(), p => p.SongCount),
            ];
            // The user's own playlists stand out.
            // The map is refilled during a refresh, while the table may still be drawing the previous playlists.
            PlaylistGridTable.Highlight = item => item is Playlist playlist
                && playlistServerMap.TryGetValue(playlist, out var server)
                && string.Equals(playlist.Owner, server.Username, StringComparison.OrdinalIgnoreCase);
            roamingSettings.ServerSettings.ServerChanged += ServerSettings_ServerChanged;
        }

        private async void ServerSettings_ServerChanged(Server server, Model.Settings.ServerSettingGroup.ServerOperation operation)
        {
            await Refresh();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.NavigationMode == NavigationMode.Back)
            {
                await InitializeCollections();
                RefreshGridTable();
            }
        }

        private void PlaylistGridTable_RowTapped(object sender, RowEvent e)
        {
            if (Application.Current is App app)
            {
                var selected = (Playlist)e.Item;
                InfoWithPicture playlistInfo = new(new ApiObject(selected.Id, playlistServerMap[selected]), null, selected.Name, selected.Owner, false, typeof(AlbumDetailPage), selected.Name[..1]);
                app.Window?.NavFrame.Navigate(typeof(PlaylistDetailPage), playlistInfo, new DrillInNavigationTransitionInfo());
            }
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshButton.IsEnabled = false;
            if (!initialized)
            {
                await InitializeCollections();
                RefreshGridTable();
                initialized = true;
            }
            RefreshButton.IsEnabled = true;
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await Refresh();
        }
        
        private async Task Refresh()
        {
            RefreshButton.IsEnabled = false;
            await InitializeCollections();
            RefreshGridTable();
            RefreshButton.IsEnabled = true;
        }

        private async Task InitializeCollections()
        {
            playlistServerMap.Clear();
            playlists.Clear();
            foreach (var server in roamingSettings.ServerSettings.ActiveServers)
            {
                foreach (var playlist in await SubsonicApiHelper.GetPlaylists(server))
                {
                    playlists.Add(playlist);
                    playlistServerMap.Add(playlist, server);
                }
            }
        }

        private void RefreshGridTable()
        {
            // A copy: the table keeps its list while InitializeCollections refills this one.
            PlaylistGridTable.ItemsSource = playlists.ToList();
        }
    }
}
