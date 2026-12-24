using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using WinSonic.Model.Api;
using WinSonic.ViewModel;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Controls;

public sealed partial class SongCollectionCommandBar : UserControl, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public IFavourite? FavObj { get; set; }
    public ApiObject? ApiObj { get; set; }
    public InfoWithPicture? ShownObj { get; set; }
    private bool _isFavourite;
    /// <summary>Whether the favourite button shows the album or artist as a favourite.</summary>
    public bool IsFavourite
    {
        get => _isFavourite;
        set
        {
            _isFavourite = value;
            // Raised even if nothing changed: a click checks or unchecks the button by itself.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavourite)));
        }
    }
    public List<Song> Songs { get; set; } = [];

    public event EmptySongsHandler? EmptySongs;
    public delegate Task<List<Song>> EmptySongsHandler();
    public SongCollectionCommandBar()
    {
        InitializeComponent();
        Loaded += SongCollectionCommandBar_Loaded;
    }

    // The API can share albums, but not artists.
    private async void SongCollectionCommandBar_Loaded(object sender, RoutedEventArgs e) => ShareButton.Visibility =
        FavObj is Album && ApiObj != null && await ApiObj.Server.MayShare() ? Visibility.Visible : Visibility.Collapsed;

    private async void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        await CheckSongs();
        SongCollectionMenu.PlayNow(Songs);
    }

    private async void PlayNextButton_Click(object sender, RoutedEventArgs e)
    {
        await CheckSongs();
        SongCollectionMenu.PlayNext(Songs);
    }

    private async void AddToQueueButton_Click(object sender, RoutedEventArgs e)
    {
        await CheckSongs();
        SongCollectionMenu.AddToQueue(Songs);
    }

    private async void FavouriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (ApiObj != null && FavObj != null)
        {
            bool favourite = !FavObj.IsFavourite;
            try
            {
                if (await SubsonicApiHelper.Star(ApiObj.Server, favourite, FavObj.Type, ApiObj.Id))
                {
                    if (ShownObj != null)
                    {
                        ShownObj.IsFavourite = favourite;
                    }
                    FavObj.IsFavourite = favourite;
                }
            }
            finally
            {
                // Also puts the button back if the server could not be reached.
                IsFavourite = FavObj.IsFavourite;
            }
        }
    }

    private async void AddToPlaylistButton_Click(object sender, RoutedEventArgs e)
    {
        await CheckSongs();
        await SongCollectionMenu.AddToPlaylist(Songs, GetContainingPage(this));
    }

    private async void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        await CheckSongs();
        SongCollectionMenu.Download(Songs, FavObj, ApiObj);
    }

    private async void ShareButton_Click(object sender, RoutedEventArgs e)
    {
        if (ApiObj != null)
        {
            await Sharing.Share(XamlRoot, ApiObj.Server, [ApiObj.Id]);
        }
    }

    private static Page GetContainingPage(DependencyObject? obj)
    {
        while (obj != null)
        {
            if (obj is Page page)
                return page;

            obj = VisualTreeHelper.GetParent(obj);
        }

        throw new Exception("Page not found.");
    }

    private async Task CheckSongs()
    {
        if (Songs.Count == 0 && EmptySongs != null)
        {
            Songs = await EmptySongs.Invoke();
        }
    }
}
