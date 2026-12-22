using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using System.Collections.Generic;
using System.Linq;
using WinSonic.Controls;
using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModels;

namespace WinSonic.Pages
{
    /// <summary>The songs that were downloaded to this device, all of them or one album or playlist. Needs no server.</summary>
    public sealed partial class DownloadsPage : Page
    {
        private readonly SongStore store = App.Current.Songs;
        public SongListViewModel ViewModel { get; } = new(App.Current.Player)
        {
            PlayBehavior = App.Current.RoamingSettings.BehaviorSettings.AlbumDoubleClickBehavior,
        };
        // What the box shows after "All songs".
        private List<(Server Server, SongCollection Collection)> collections = [];
        // Each song's place in the list, so a playlist is shown in its order.
        private Dictionary<Song, int> positions = new(ReferenceEqualityComparer.Instance);
        // Set while the box is filled, which isn't the user choosing something.
        private bool filling;
        private bool refreshing;

        public DownloadsPage()
        {
            InitializeComponent();
            SongTable.Setup(GridTable, ViewModel,
                GridTableColumn.For<Song>("#", new GridLength(60, GridUnitType.Pixel),
                    s => positions.TryGetValue(s, out int position) ? position.ToString() : null,
                    s => positions.GetValueOrDefault(s)),
                SongTable.Title(4), SongTable.Artist(2), SongTable.Album(3),
                GridTableColumn.For<Song>("Size", new GridLength(90, GridUnitType.Pixel),
                    s => FormatSize(store.GetSize(s)), s => store.GetSize(s)));
            GridTable.EmptyText = "Nothing is downloaded yet. Choose \u201cDownload\u201d in the menu of a song, album or playlist.";
        }

        /// <summary>A file size as people read it, e.g. 8.5 MB.</summary>
        public static string FormatSize(long bytes) => bytes >= 1L << 30
            ? $"{bytes / (double)(1L << 30):0.0} GB"
            : $"{bytes / (double)(1 << 20):0.0} MB";

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            store.Changed -= Store_Changed; // Loaded can come twice.
            store.Changed += Store_Changed;
            Refresh();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e) => store.Changed -= Store_Changed;

        // Raised on any thread, and several times per song.
        private void Store_Changed(object? sender, EventArgs e)
        {
            if (!refreshing)
            {
                refreshing = true;
                DispatcherQueue.TryEnqueue(() =>
                {
                    refreshing = false;
                    Refresh();
                });
            }
        }

        private (Server Server, SongCollection Collection)? Selected =>
            CollectionBox.SelectedIndex > 0 ? collections[CollectionBox.SelectedIndex - 1] : null;

        private void Refresh()
        {
            var current = store.GetCollections();
            if (CollectionBox.Items.Count == 0 || !current.SequenceEqual(collections))
            {
                var selected = Selected;
                filling = true;
                collections = current;
                CollectionBox.ItemsSource = collections
                    .Select(c => $"{(c.Collection.IsPlaylist ? "Playlist" : "Album")}: {c.Collection.Name}").Prepend("All songs").ToList();
                CollectionBox.SelectedIndex = selected == null ? 0 : collections.IndexOf(selected.Value) + 1;
                filling = false;
            }
            ShowSongs();
            ShowStatus();
        }

        private void ShowSongs()
        {
            var songs = Selected is var (server, collection) ? store.GetDownloads(server, collection) : store.GetDownloads();
            // The cache changes as well while music plays; the table would lose its place for nothing.
            if (!songs.SequenceEqual(ViewModel.Songs))
            {
                positions = new(ReferenceEqualityComparer.Instance);
                for (int i = 0; i < songs.Count; i++)
                {
                    positions.TryAdd(songs[i], i + 1);
                }
                ViewModel.Load(songs);
            }
            PlayAllButton.IsEnabled = AddAllButton.IsEnabled = RemoveAllButton.IsEnabled = songs.Count > 0;
        }

        private void ShowStatus()
        {
            var status = store.Status;
            StatusText.Text = status.Waiting > 0
                ? $"Downloading {status.Current?.Title}{(status.Waiting > 1 ? $" and {status.Waiting - 1:N0} more" : "")}\u2026"
                : status.Error != null
                    ? $"{status.Failed:N0} not downloaded. {App.DescribeError(status.Error)}"
                    : ViewModel.Songs.Count > 0
                        ? $"{(ViewModel.Songs.Count == 1 ? "1 song" : $"{ViewModel.Songs.Count:N0} songs")}, {FormatSize(ViewModel.Songs.Distinct().Sum(store.GetSize))}"
                        : "";
            ToolTipService.SetToolTip(StatusText, StatusText.Text);
            RetryButton.Visibility = status.Failed > 0 && status.Waiting == 0 ? Visibility.Visible : Visibility.Collapsed;
            CancelButton.Visibility = status.Waiting > 0 || status.Failed > 0 ? Visibility.Visible : Visibility.Collapsed;
            CancelButton.Content = status.Waiting > 0 ? "Cancel" : "Dismiss";
        }

        private void CollectionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!filling)
            {
                ShowSongs();
                ShowStatus();
            }
        }

        private void RetryButton_Click(object sender, RoutedEventArgs e) => store.ResumeDownloads(retryFailed: true);

        private void CancelButton_Click(object sender, RoutedEventArgs e) => store.CancelDownloads();

        private void PlayAllButton_Click(object sender, RoutedEventArgs e) => App.Current.Player.PlayNow(ViewModel.Songs);

        private void AddAllButton_Click(object sender, RoutedEventArgs e) => App.Current.Player.Enqueue(ViewModel.Songs);

        private async void OpenFolderButton_Click(object sender, RoutedEventArgs e) => await App.OpenFolder(store.DownloadFolder);

        private async void RemoveAllButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = Selected;
            var songs = ViewModel.Songs;
            var dialog = DeleteConfirmationContentDialog.CreateDialog(XamlRoot);
            dialog.Title = selected == null ? "Remove all downloads?" : $"Remove \u201c{selected.Value.Collection.Name}\u201d from this device?";
            dialog.Content = selected == null
                ? "The songs stay on the server."
                : "The songs stay on the server. Ones that another downloaded album or playlist has stay here, too.";
            dialog.PrimaryButtonText = "Remove";
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
            if (selected is var (server, collection))
            {
                store.Remove(server, collection);
            }
            else
            {
                store.Remove(songs);
            }
        }

        private void GridTable_RowDoubleTapped(object sender, RowEvent e) => ViewModel.PlayCommand.Execute((Song)e.Item);

        private FlyoutBase GridTable_RowRightTapped(object sender, RowEvent e) => SongMenu.Create(ViewModel, (Song)e.Item, this);
    }
}
