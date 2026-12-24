using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.ComponentModel;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.Pages.Details;
using WinSonic.ViewModel;
using WinSonic.ViewModels;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class AlbumDetailPage : Page, INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        public InfoWithPicture? DetailedObject { get; set; }
        public SongListViewModel ViewModel { get; } = new(App.Current.Player)
        {
            PlayBehavior = App.Current.RoamingSettings.BehaviorSettings.AlbumDoubleClickBehavior,
        };
        private bool shouldAnimate = false;

        public AlbumDetailPage()
        {
            InitializeComponent();
            SongTable.Setup(SongGridTable, ViewModel, SongTable.Track(), SongTable.Title(4), SongTable.Artist(3));
            SongGridTable.EmptyText = "This album has no songs.";
        }

        /// <summary>The album's parts that move to and from the page it was opened from.</summary>
        internal AlbumsView? GetAlbum() => DetailedObject == null ? null : new(this,
            new AlbumParts[] { new(DetailedObject.ApiObject, detailedImage, 0, DetailedObject.ListImage, namePanel, titleTextBlock, artistTextBlock, [detailedImage]) },
            [Stars, NoteTextBlock, moreInfoPanel]);

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            // Store the item to be used in binding to UI
            if (e.Parameter is InfoWithPicture info)
            {
                DetailedObject = info;

                ConnectedAnimation imageAnimation = ConnectedAnimationService.GetForCurrentView().GetAnimation("OpenPictureControlItemAnimation");
                if (imageAnimation != null)
                {
                    // Connected animation + coordinated animation
                    imageAnimation.TryStart(detailedImage, new List<UIElement> { coordinatedPanel });

                    ConnectedAnimation backImageAnimation = ConnectedAnimationService.GetForCurrentView().GetAnimation("ArtistToAlbumAnimation");
                    if (backImageAnimation != null && DetailedObject?.BackIconUri != null)
                    {
                        backImageAnimation.TryStart(backImage);
                    }
                    shouldAnimate = true;

                }
            }
            else if (e.Parameter is Album album)
            {
                DetailedObject = new InfoWithPicture(album, album.CoverImageUrl, album.Title, album.Artist, album.IsFavourite, typeof(AlbumDetailPage), album.Title[..1]);
            }

            CommandBar.ShownObj = DetailedObject;
            if (DetailedObject?.ApiObject is Album albumObj)
            {
                CommandBar.ApiObj = DetailedObject.ApiObject;
                CommandBar.FavObj = albumObj;
                CommandBar.IsFavourite = albumObj.IsFavourite;
                Stars.Item = albumObj;
            }
        }

        // Create connected animation back to collection page.
        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);

            if (e.NavigationMode == NavigationMode.Back && shouldAnimate)
            {
                ConnectedAnimationService.GetForCurrentView().PrepareToAnimate("ClosePictureControlItemAnimation", detailedImage);
                if (e.SourcePageType == typeof(ArtistDetailPage))
                {
                    ConnectedAnimationService.GetForCurrentView().PrepareToAnimate("BackFromAlbumArtistAnimation", backImage);
                }
            }
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadSongs();
            await LoadNotes();
        }

        private async Task LoadSongs()
        {
            if (DetailedObject == null)
            {
                return;
            }
            SongGridTable.ShowLoading();
            int? rating = Stars.Item?.Rating;
            try
            {
                var album = await SubsonicApiHelper.GetAlbum(DetailedObject.ApiObject.Server, DetailedObject.ApiObject.Id);
                var songs = album?.Song.Select(song => new Song(song, DetailedObject.ApiObject.Server)).ToList() ?? [];
                // Unless the user rated it meanwhile.
                if (album != null && Stars.Item is Album rated && rated.Rating == rating)
                {
                    rated.Rating = new Album(album, rated.Server).Rating;
                    Stars.Item = rated;
                }
                CommandBar.Songs.Clear();
                CommandBar.Songs.AddRange(songs);
                ViewModel.Load(songs);
                SongGridTable.ClearMessage();
            }
            catch (Exception ex)
            {
                SongGridTable.ShowMessage(App.DescribeError(ex), "Retry", async () => await LoadSongs());
            }
        }

        /// <summary>The album's description. Optional: without it the page works as well.</summary>
        private async Task LoadNotes()
        {
            if (DetailedObject == null)
            {
                return;
            }
            try
            {
                var albumInfo = await SubsonicApiHelper.GetAlbumInfo(DetailedObject.ApiObject.Server, DetailedObject.ApiObject.Id);
                NoteTextBlock.Text = albumInfo?.Notes;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Album notes failed: {ex.Message}");
            }
        }

        private void SongGridTable_RowDoubleTapped(object sender, RowEvent e)
        {
            ViewModel.PlayCommand.Execute((Song)e.Item);
        }

        private FlyoutBase SongGridTable_RowRightTapped(object sender, RowEvent e)
        {
            return SongMenu.Create(ViewModel, (Song)e.Item, this);
        }
    }
}
