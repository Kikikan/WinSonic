using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Controls;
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
    public sealed partial class PlaylistPage : Page, IFlightPage
    {
        private readonly RoamingSettings roamingSettings = ((App)Application.Current).RoamingSettings;
        private bool initialized = false;
        private List<Playlist> playlists = [];
        private Dictionary<Playlist, Server> playlistServerMap = [];
        private ApiObject? opened;
        public PlaylistPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            PlaylistGridTable.Columns = new List<GridTableColumn> {
                GridTableColumn.For<Playlist>("Name", new GridLength(4, GridUnitType.Star), p => p.Name),
                GridTableColumn.For<Playlist>("Description", new GridLength(3, GridUnitType.Star), p => p.Comment),
                GridTableColumn.For<Playlist>("Owner", new GridLength(2, GridUnitType.Star), p => p.Owner),
                GridTableColumn.For<Playlist>("Tracks", new GridLength(80, GridUnitType.Pixel), p => p.SongCount.ToString(), p => p.SongCount),
            };
            PlaylistGridTable.EmptyText = "No playlists yet. Create one with \u201cAdd to Playlist\u201d in a song's menu.";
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
                await Refresh(keepRows: true); // A playlist may have been edited or deleted.
            }
        }

        private void PlaylistGridTable_RowTapped(object sender, RowEvent e)
        {
            if (Application.Current is App app)
            {
                var selected = (Playlist)e.Item;
                opened = new ApiObject(selected.Id, playlistServerMap[selected]);
                InfoWithPicture playlistInfo = new(opened, null, selected.Name, selected.Owner ?? "", false, typeof(AlbumDetailPage), selected.Name[..1]);
                app.Window?.OpenItem(typeof(PlaylistDetailPage), playlistInfo);
            }
        }

        /// <summary>The name of the last playlist that was opened, which moves to and from the playlist's page.</summary>
        AlbumsView? IFlightPage.GetView(Type other) =>
            playlists.Find(p => p.Id == opened?.Id && playlistServerMap[p] == opened?.Server) is Playlist playlist
            && PlaylistGridTable.GetCell(playlist, 0) is TextBlock name
                ? new(PlaylistGridTable, [new(opened!, null, 0, null, name, name, null, [])], [HeaderText]) // Where the name comes from.
                : null;

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (!initialized)
            {
                await Refresh();
                initialized = true;
            }
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await Refresh();
        }
        
        /// <param name="keepRows">Shows the old rows until the new ones are there.</param>
        private async Task Refresh(bool keepRows = false)
        {
            RefreshButton.IsEnabled = false;
            try
            {
                if (!roamingSettings.ServerSettings.ActiveServers.Any())
                {
                    playlists.Clear();
                    RefreshGridTable();
                    PlaylistGridTable.ShowMessage("No server is set up yet.", "Add a server", () => App.Current.Window?.OpenSettings());
                    return;
                }
                if (!keepRows)
                {
                    PlaylistGridTable.ShowLoading();
                }
                if (await InitializeCollections() || !keepRows)
                {
                    RefreshGridTable();
                }
                PlaylistGridTable.ClearMessage();
            }
            catch (Exception ex)
            {
                PlaylistGridTable.ShowMessage(App.DescribeError(ex), "Retry", async () => await Refresh());
            }
            finally
            {
                RefreshButton.IsEnabled = true;
            }
        }

        /// <summary>Loads the playlists; returns whether they are different from before.</summary>
        private async Task<bool> InitializeCollections()
        {
            List<Playlist> loaded = [];
            Dictionary<Playlist, Server> servers = [];
            foreach (var server in roamingSettings.ServerSettings.ActiveServers)
            {
                foreach (var playlist in await SubsonicApiHelper.GetPlaylists(server))
                {
                    loaded.Add(playlist);
                    servers.Add(playlist, server);
                }
            }
            if (loaded.Select(p => Shown(p, servers)).SequenceEqual(playlists.Select(p => Shown(p, playlistServerMap))))
            {
                return false;
            }
            playlists = loaded;
            playlistServerMap = servers;
            return true;

            static object Shown(Playlist p, Dictionary<Playlist, Server> servers) =>
                (servers[p], p.Id, p.Name, p.Comment, p.Owner, p.SongCount);
        }

        private void RefreshGridTable()
        {
            // A copy: the table keeps its list while InitializeCollections refills this one.
            PlaylistGridTable.ItemsSource = playlists.ToList();
        }
    }
}
