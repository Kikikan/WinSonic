using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.ViewModel;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages.Details;

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class ArtistDetailPage : Page, INotifyPropertyChanged, IFlightPage
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    public InfoWithPicture? DetailedObject { get; set; }
    private bool _initialized = false;
    public ArtistDetailPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
    }

    /// <summary>The artist, or the last album that was opened.</summary>
    AlbumsView? IFlightPage.GetView(Type other) => other == typeof(AlbumDetailPage) ? AlbumControl.GetOpened()
        : DetailedObject == null ? null : new(this,
            [new(DetailedObject.ApiObject, detailedImage, 0, DetailedObject.ListImage, namePanel, titleTextBlock, subtitleTextBlock, [detailedImage])],
            [NoteTextBlock, moreInfoPanel]);

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        var opened = e.Parameter switch
        {
            InfoWithPicture info => info,
            DetailedArtist artist => new InfoWithPicture(artist, artist.MediumImageUri, artist.Name, "", artist.IsFavourite, typeof(ArtistDetailPage), artist.Name[..1]),
            _ => null,
        };
        // Coming back from an album keeps the page as it was. But the page is reused, so it may show another artist by now.
        if (opened == null || e.NavigationMode == NavigationMode.Back && opened.ApiObject.Id == DetailedObject?.ApiObject.Id
            && opened.ApiObject.Server == DetailedObject.ApiObject.Server)
        {
            return;
        }

        DetailedObject = opened;
        Bindings.Update();
        _initialized = false;
        NoteTextBlock.Text = "";
        AlbumControl.Items.Clear();
        CommandBar.Songs = [];
        if (opened.ApiObject is DetailedArtist artistObj)
        {
            CommandBar.ShownObj = opened;
            CommandBar.ApiObj = artistObj;
            CommandBar.FavObj = artistObj;
            CommandBar.IsFavourite = artistObj.IsFavourite;
        }
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        if (e.SourcePageType != typeof(AlbumDetailPage) && e.SourcePageType != typeof(PlayerPage))
        {
            NavigationCacheMode = NavigationCacheMode.Disabled;
        }
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized || DetailedObject is not InfoWithPicture shown)
        {
            return;
        }
        _initialized = true;
        try
        {
            await Load(shown);
        }
        catch
        {
            if (ReferenceEquals(shown, DetailedObject))
            {
                _initialized = false; // Tried again when the page is next shown.
            }
            throw;
        }
    }

    private async Task Load(InfoWithPicture shown)
    {
        var server = shown.ApiObject.Server;
        var artistInfo = await SubsonicApiHelper.GetArtist(server, shown.ApiObject.Id);
        if (!ReferenceEquals(shown, DetailedObject))
        {
            return; // Another artist was opened meanwhile.
        }
        AlbumControl.Items.Clear();
        foreach (var album in artistInfo.Album ?? [])
        {
            Album albumObj = new(album, server);
            AlbumControl.Items.Add(new InfoWithPicture(albumObj, albumObj.CoverImageUrl, albumObj.Title, albumObj.Artist, albumObj.IsFavourite, typeof(AlbumDetailPage), ""));
        }

        var artistInfo2 = await SubsonicApiHelper.GetArtistInfo(server, shown.ApiObject.Id);
        if (artistInfo2 != null && ReferenceEquals(shown, DetailedObject))
        {
            NoteTextBlock.Text = artistInfo2.Biography;
        }
    }

    private async Task<List<Song>> EmptySongs()
    {
        return await GetSongs();
    }

    private async Task<List<Song>> GetSongs()
    {
        var list = new List<Song>();
        var albums = AlbumControl.Items
            .Select(info => info.ApiObject)
            .Select(api => api as Album)
            .ToList();

        foreach (var album in albums)
        {
            if (album != null)
            {
                var rs = await SubsonicApiHelper.GetAlbum(album.Server, album.Id);
                if (rs != null)
                {
                    foreach (var child in rs.Song ?? [])
                    {
                        list.Add(new Song(child, album.Server));
                    }
                }
            }
        }
        return list;
    }
}
