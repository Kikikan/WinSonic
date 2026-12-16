using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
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
            SongGridTable.Columns = [
                SongColumns.Track(),
                SongColumns.Title(4),
                SongColumns.Artist(3),
                SongColumns.Time(),
            ];
            SongGridTable.Highlight = item => ((Song)item).IsFavourite;
            ViewModel.SongChanged += (_, song) => SongGridTable.Refresh(song);
        }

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
                    imageAnimation.TryStart(detailedImage, [coordinatedPanel]);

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
            if (DetailedObject != null)
            {
                var albumInfo = await SubsonicApiHelper.GetAlbumInfo(DetailedObject.ApiObject.Server, DetailedObject.ApiObject.Id);
                if (albumInfo != null)
                {
                    NoteTextBlock.Text = albumInfo.Notes;
                }
                var album = await SubsonicApiHelper.GetAlbum(DetailedObject.ApiObject.Server, DetailedObject.ApiObject.Id);
                if (album != null)
                {
                    var songs = album.Song.Select(song => new Song(song, DetailedObject.ApiObject.Server)).ToList();
                    CommandBar.Songs.AddRange(songs);
                    ViewModel.Load(songs);
                }
            }
        }

        private void SongGridTable_RowDoubleTapped(object sender, RowEvent e)
        {
            ViewModel.PlayCommand.Execute((Song)e.Item);
        }

        private CommandBarFlyout SongGridTable_RowRightTapped(object sender, RowEvent e)
        {
            return SongCommandBarFlyout.Create(ViewModel, (Song)e.Item, this);
        }
    }
}
