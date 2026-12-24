using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModel;
using WinSonic.ViewModels;

namespace WinSonic.Pages.Details;

/// <summary>The albums and songs of a genre.</summary>
public sealed partial class GenreDetailPage : Page, IFlightPage
{
    private MusicGenre? genre;
    private AlbumPager? albums;
    // Loaded when first needed, by the songs tab or a command, and then shared by both.
    private Task<List<Song>>? songs;
    private bool songsShown;
    public SongListViewModel ViewModel { get; } = new(App.Current.Player);

    public GenreDetailPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
        SongTable.Setup(SongGridTable, ViewModel, SongTable.Title(4), SongTable.Artist(2), SongTable.Album(3));
        SongGridTable.EmptyText = "This genre has no songs.";
    }

    /// <summary>The header, which the genre's tile turns into, or the last album that was opened.</summary>
    AlbumsView? IFlightPage.GetView(Type other)
    {
        if (other == typeof(GenrePage))
        {
            return genre == null ? null : new(this, [new(genre, null, 0, null, HeaderPanel, NameTextBlock, SummaryTextBlock, [])],
                [Commands, ViewSelector, AlbumsPanel, SongGridTable]);
        }
        return AlbumsPanel.Visibility == Visibility.Visible ? AlbumControl.GetOpened() : null;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Coming back from an album keeps the page as it was.
        if (e.Parameter is MusicGenre opened && opened != genre)
        {
            genre = opened;
            NameTextBlock.Text = genre.Name;
            SummaryTextBlock.Text = genre.Summary;
            songs = null;
            songsShown = false;
            ViewModel.Load([]);
            ViewSelector.SelectedItem = AlbumsTab;
            LoadAlbums();
        }
    }

    private void LoadAlbums()
    {
        if (genre == null)
        {
            return;
        }
        var pager = albums = new AlbumPager(genre);
        AlbumMessagePanel.Visibility = Visibility.Collapsed;
        AlbumControl.UpdateAction = null;
        AlbumControl.Items.Clear();
        AlbumControl.UpdateAction = () => AddAlbums(pager);
    }

    /// <summary>Adds the next albums; returns whether there may be more.</summary>
    private async Task<bool> AddAlbums(AlbumPager pager)
    {
        try
        {
            var page = await pager.NextPage();
            if (pager != albums)
            {
                return true; // Another genre was opened meanwhile: carry on with its albums.
            }
            foreach (var album in page)
            {
                AlbumControl.Items.Add(new InfoWithPicture(album, album.CoverImageUrl, album.Title, album.Artist, album.IsFavourite,
                    typeof(AlbumDetailPage), ""));
            }
            if (AlbumControl.Items.Count == 0 && !pager.HasMore)
            {
                ShowAlbumMessage("This genre has no albums.", false);
            }
            return pager.HasMore;
        }
        catch (Exception ex)
        {
            if (pager != albums)
            {
                return true;
            }
            AlbumControl.Items.Clear();
            ShowAlbumMessage(App.DescribeError(ex), true);
            return false;
        }
    }

    private void ShowAlbumMessage(string text, bool canRetry)
    {
        AlbumMessageText.Text = text;
        AlbumRetryButton.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
        AlbumMessagePanel.Visibility = Visibility.Visible;
    }

    private void AlbumRetryButton_Click(object sender, RoutedEventArgs e) => LoadAlbums();

    /// <summary>The genre's songs, loaded once; a failed load is tried again next time.</summary>
    private Task<List<Song>> GetSongs()
    {
        if (songs == null || songs.IsFaulted || songs.IsCanceled)
        {
            songs = genre!.GetSongs();
        }
        return songs;
    }

    private async Task ShowSongs()
    {
        var shown = genre;
        if (shown == null || songsShown)
        {
            return;
        }
        SongGridTable.ShowLoading("Loading songs…");
        try
        {
            var list = await GetSongs();
            if (shown != genre)
            {
                return;
            }
            ViewModel.Load(list);
            songsShown = true;
            SongGridTable.ClearMessage();
        }
        catch (Exception ex)
        {
            if (shown == genre)
            {
                SongGridTable.ShowMessage(App.DescribeError(ex), "Retry", async () => await ShowSongs());
            }
        }
    }

    private async void ViewSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        // Also raised while the page is still being built.
        if (AlbumsPanel == null || SongGridTable == null)
        {
            return;
        }
        bool showSongs = sender.SelectedItem == SongsTab;
        AlbumsPanel.Visibility = showSongs ? Visibility.Collapsed : Visibility.Visible;
        SongGridTable.Visibility = showSongs ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded) // Not when another genre is opened, which starts with the albums again.
        {
            Motion.Enter(showSongs ? SongGridTable : AlbumsPanel, showSongs ? Motion.TabOffset : -Motion.TabOffset);
        }
        if (showSongs)
        {
            await ShowSongs();
        }
    }

    private async void PlayButton_Click(object sender, RoutedEventArgs e) => SongCollectionMenu.PlayNow(await GetSongs());

    private async void ShuffleButton_Click(object sender, RoutedEventArgs e) => SongCollectionMenu.ShufflePlay(await GetSongs());

    private async void PlayNextButton_Click(object sender, RoutedEventArgs e) => SongCollectionMenu.PlayNext(await GetSongs());

    private async void AddToQueueButton_Click(object sender, RoutedEventArgs e) => SongCollectionMenu.AddToQueue(await GetSongs());

    private FlyoutBase AlbumControl_RightTappedPicture(int index, InfoWithPicture picture)
    {
        var album = (Album)picture.ApiObject;
        return SongCollectionMenu.Create(album, album, () => SubsonicApiHelper.GetSongs(album), this, picture);
    }

    private void SongGridTable_RowDoubleTapped(object sender, RowEvent e) => ViewModel.PlayCommand.Execute((Song)e.Item);

    private FlyoutBase SongGridTable_RowRightTapped(object sender, RowEvent e) => SongMenu.Create(ViewModel, (Song)e.Item, this);
}
