using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModel;
using WinSonic.ViewModels;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages.Details
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class PlaylistDetailPage : Page, INotifyPropertyChanged, IFlightPage
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        public InfoWithPicture? DetailedObject { get; set; }
        public DetailedPlaylistAdapter Playlist { get; private set; }
        private readonly App app = App.Current;
        public SongListViewModel ViewModel { get; } = new(App.Current.Player)
        {
            PlayBehavior = App.Current.RoamingSettings.BehaviorSettings.PlaylistDoubleClickBehavior,
        };
        /// <summary>Each song's position in the playlist, by reference: a playlist can hold the same song twice.</summary>
        private Dictionary<Song, int> positions = new(ReferenceEqualityComparer.Instance);
        private bool IsOwner;

        public PlaylistDetailPage()
        {
            InitializeComponent();
            SongTable.Setup(SongGridTable, ViewModel,
                GridTableColumn.For<Song>("#", new GridLength(60, GridUnitType.Pixel),
                    s => positions.TryGetValue(s, out int position) ? position.ToString() : null,
                    s => positions.GetValueOrDefault(s)),
                SongTable.Title(4),
                SongTable.Artist(3),
                SongTable.Album(3));
            SongGridTable.EmptyText = "This playlist is empty. Add songs with \u201cAdd to Playlist\u201d in a song's menu.";
        }

        /// <summary>The name, which moves here from the list of playlists.</summary>
        AlbumsView? IFlightPage.GetView(Type other) => DetailedObject == null ? null : new(this,
            [new(DetailedObject.ApiObject, null, 0, null, TitleText, TitleText, null, [])], [OwnerText, NoteTextBlock, moreInfoPanel]);

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is InfoWithPicture info)
            {
                DetailedObject = info;
            }
            else if (e.Parameter is DetailedPlaylist playlist)
            {
                DetailedObject = new InfoWithPicture(playlist, null, playlist.Name, playlist.Owner, playlist.Owner == playlist.Server.Username, typeof(PlaylistDetailPage), playlist.Name[..1]);
            }
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadPlaylist();
            ShareButton.Visibility = DetailedObject != null && await DetailedObject.ApiObject.Server.MayShare()
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task LoadPlaylist()
        {
            if (DetailedObject == null)
            {
                return;
            }
            SongGridTable.ShowLoading();
            try
            {
                Playlist = new(await SubsonicApiHelper.GetPlaylist(DetailedObject.ApiObject.Server, DetailedObject.ApiObject.Id));
            }
            catch (Exception ex)
            {
                SongGridTable.ShowMessage(App.DescribeError(ex), "Retry", async () => await LoadPlaylist());
                return;
            }
            OnPropertyChanged(nameof(Playlist));
            IsOwner = string.Equals(Playlist.Playlist.Owner, Playlist.Playlist.Server.Username, StringComparison.OrdinalIgnoreCase);
            OnPropertyChanged(nameof(IsOwner));
            ShowSongs();
            SongGridTable.ClearMessage();
        }

        private void ShowSongs()
        {
            positions = new(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < Playlist.Songs.Count; i++)
            {
                positions.TryAdd(Playlist.Songs[i], i + 1);
            }
            ViewModel.Load(Playlist.Songs);
        }

        private void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            App.Current.Player.PlayNow(Playlist.Songs);
        }

        private void AddToQueueButton_Click(object sender, RoutedEventArgs e)
        {
            App.Current.Player.Enqueue(Playlist.Songs);
        }

        private void PlayNextButton_Click(object sender, RoutedEventArgs e)
        {
            App.Current.Player.PlayNext(Playlist.Songs);
        }

        private void DownloadButton_Click(object sender, RoutedEventArgs e)
        {
            if (Playlist != null) // Still loading.
            {
                App.Current.Download(Playlist.Songs, new SongCollection(Playlist.Playlist.Id, Playlist.Playlist.Name, IsPlaylist: true));
            }
        }

        // The API can't share a playlist itself, only songs.
        private async void ShareButton_Click(object sender, RoutedEventArgs e)
        {
            if (Playlist == null || Playlist.Songs.Count == 0)
            {
                App.Current.Window?.ShowNotice("There are no songs to share.", "Share");
                return;
            }
            await Sharing.Share(XamlRoot, Playlist.Playlist.Server, [.. Playlist.Songs.Select(s => s.Id)], Playlist.Playlist.Name,
                "This shares the songs that are in the playlist now. Changing the playlist later doesn't change the link.");
        }

        private void SongGridTable_RowDoubleTapped(object sender, RowEvent e)
        {
            ViewModel.PlayCommand.Execute((Song)e.Item);
        }

        private FlyoutBase SongGridTable_RowRightTapped(object sender, RowEvent e)
        {
            return SongMenu.Create(ViewModel, (Song)e.Item, this);
        }

        private async void EditButton_Click(object sender, RoutedEventArgs e)
        {
            if (DetailedObject != null)
            {
                ContentDialog dialog = new()
                {
                    Title = "Editing playlist",
                    Content = new UpdatePlaylistDialog(Playlist),
                    PrimaryButtonText = "Update",
                    CloseButtonText = "Cancel",
                    XamlRoot = XamlRoot,
                    Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
                    DefaultButton = ContentDialogButton.Primary
                };
                var result = await dialog.ShowAsync();
                if (result == ContentDialogResult.Primary)
                {
                    Playlist.SaveChanges();
                    await SubsonicApiHelper.UpdatePlaylist(Playlist.Playlist);
                }
                else
                {
                    Playlist.UndoChanges();
                }
                ShowSongs();
            }
        }

        private async void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (DetailedObject != null)
            {
                ContentDialog dialog = DeleteConfirmationContentDialog.CreateDialog(XamlRoot);
                var result = await dialog.ShowAsync();
                if (result == ContentDialogResult.Primary)
                {
                    await SubsonicApiHelper.DeletePlaylist(DetailedObject.ApiObject.Server, DetailedObject.ApiObject.Id);
                    app?.Window?.NavFrame.GoBack();
                }
            }
        }
    }
}
