using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModel;
using WinSonic.ViewModels;
using static WinSonic.Model.Api.SubsonicApiHelper;

namespace WinSonic.Pages;

/// <summary>What to open an <see cref="AlbumListPage"/> with.</summary>
/// <param name="First">The start of the list as the home page shows it, which is there before the server has answered.</param>
public sealed record AlbumListRequest(AlbumListType List, IReadOnlyList<InfoWithPicture> First);

/// <summary>All of an album list that the home page shows the start of. The parameter is an <see cref="AlbumListRequest"/>.</summary>
public sealed partial class AlbumListPage : Page
{
    private AlbumPager? albums;
    private PictureControlPage albumControl = new();

    internal AlbumListType List { get; private set; }

    /// <summary>The albums' parts that move to and from the home page or an album's own.</summary>
    internal AlbumsView GetAlbums() => albumControl.GetView([TitleTextBlock]);

    public AlbumListPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
    }

    public static string GetTitle(AlbumListType list) => list switch
    {
        AlbumListType.newest => "Recently added",
        AlbumListType.frequent => "Most played",
        AlbumListType.recent => "Recently played",
        AlbumListType.highest => "Highest rated",
        _ => "Albums",
    };

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Coming back from an album keeps the page as it was.
        if (e.Parameter is AlbumListRequest request && (albums == null || e.NavigationMode == NavigationMode.New))
        {
            List = request.List;
            TitleTextBlock.Text = GetTitle(List);
            LoadAlbums(request.First);
        }
    }

    private void LoadAlbums(IReadOnlyList<InfoWithPicture> first)
    {
        var servers = App.Current.RoamingSettings.ServerSettings.ActiveServers;
        var pager = albums = new AlbumPager(servers, List, 24);
        MessagePanel.Visibility = Visibility.Collapsed;
        // A new one, because the old one is still scrolled to where the last list was left.
        albumControl = new PictureControlPage();
        albumControl.DisableItemTransitions();
        albumControl.OpenItem = picture => App.Current.Window?.OpenAlbum(picture);
        albumControl.RightTappedPicture += AlbumControl_RightTappedPicture;
        foreach (var picture in first)
        {
            albumControl.Items.Add(picture);
        }
        AlbumHost.Child = albumControl;
        // Several servers' lists are merged on the home page and not here, so only one server's can be compared.
        bool check = servers.Count == 1;
        albumControl.UpdateAction = async () =>
        {
            bool checkNow = check;
            check = false;
            return await AddAlbums(pager, checkNow);
        };
    }

    /// <summary>Adds the next albums; returns whether there may be more.</summary>
    /// <param name="check">Whether to start over if the albums from the home page aren't the start of the list any more.</param>
    private async Task<bool> AddAlbums(AlbumPager pager, bool check)
    {
        try
        {
            var page = await pager.NextPage();
            if (pager != albums)
            {
                return true; // Another list was opened meanwhile: carry on with its albums.
            }
            var items = albumControl.Items;
            if (check && !page.Take(items.Count).Select(a => a.Id).SequenceEqual(items.Select(i => i.ApiObject.Id)))
            {
                items.Clear();
            }
            var shown = items.Select(i => (i.ApiObject.Server, i.ApiObject.Id)).ToHashSet();
            HashSet<InfoWithPicture> added = [];
            foreach (var album in page.Where(a => !shown.Contains((a.Server, a.Id))))
            {
                var picture = new InfoWithPicture(album, album.CoverImageUrl, album.Title, album.Artist, album.IsFavourite,
                    typeof(AlbumDetailPage), "");
                items.Add(picture);
                added.Add(picture);
            }
            // Only those that fill the page: what is loaded while scrolling should just be there.
            if (added.Count > 0 && albumControl.IsAtTop)
            {
                App.Current.Window?.EnterAlbums(this, added);
            }
            if (items.Count == 0 && !pager.HasMore)
            {
                ShowMessage(List switch
                {
                    AlbumListType.newest => "No albums yet",
                    AlbumListType.highest => "No rated albums yet",
                    _ => "Nothing played yet",
                }, false);
            }
            return pager.HasMore;
        }
        catch (Exception ex)
        {
            if (pager != albums)
            {
                return true;
            }
            albumControl.Items.Clear();
            ShowMessage(App.DescribeError(ex), true);
            return false;
        }
    }

    private void ShowMessage(string text, bool canRetry)
    {
        MessageText.Text = text;
        RetryButton.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
        MessagePanel.Visibility = Visibility.Visible;
    }

    private void RetryButton_Click(object sender, RoutedEventArgs e) => LoadAlbums([]);

    private FlyoutBase AlbumControl_RightTappedPicture(int index, InfoWithPicture picture)
    {
        var album = (Album)picture.ApiObject;
        return SongCollectionMenu.Create(album, album, () => GetSongs(album), this, picture);
    }
}
