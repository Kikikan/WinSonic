using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.Player;
using WinSonic.ViewModels;

namespace WinSonic.Pages.Player
{
    /// <summary>
    /// Music related to the playing song: similar songs, and the top songs of its artist. It follows the playing song.
    /// </summary>
    public sealed partial class RelatedPage : Page
    {
        private readonly PlayerService player = App.Current.Player;
        private readonly Suggestions similar;
        private readonly Suggestions top;

        public SongListViewModel Similar { get; } = new(App.Current.Player) { KeepQueue = true };
        public SongListViewModel Top { get; } = new(App.Current.Player) { KeepQueue = true };

        public RelatedPage()
        {
            InitializeComponent();
            similar = new(Similar, SimilarGridTable, "The server found no similar songs.",
                song => (song.Server, song.Id), song => SubsonicApiHelper.GetSimilarSongs(song));
            // By artist: playing one of the top songs keeps the list, and the place in it.
            top = new(Top, TopGridTable, "The server has no top songs for this artist.",
                song => (song.Server, song.MainArtist), song => SubsonicApiHelper.GetTopSongs(song));
        }

        /// <summary>One tab: its list, and what it was loaded for.</summary>
        private sealed class Suggestions
        {
            public SongListViewModel List { get; }
            public GridTable Table { get; }
            public Func<Song, (Model.Server, string)> KeyOf { get; }
            public Func<Song, Task<List<Song>>> Fetch { get; }
            /// <summary>What is shown or being loaded; null if nothing is, so it gets loaded next time.</summary>
            public (Model.Server, string)? Key { get; set; }
            /// <summary>Counts the loads, to drop the answer of one that has been overtaken.</summary>
            public int Version { get; set; }

            public Suggestions(SongListViewModel list, GridTable table, string emptyText,
                Func<Song, (Model.Server, string)> keyOf, Func<Song, Task<List<Song>>> fetch)
            {
                List = list;
                Table = table;
                KeyOf = keyOf;
                Fetch = fetch;
                SongTable.Setup(table, list, SongTable.Title(3), SongTable.Artist(2), SongTable.Album(2));
                table.EmptyText = emptyText;
            }
        }

        private Suggestions Shown => ViewSelector.SelectedItem == TopTab ? top : similar;

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            player.CurrentSongChanged += Player_CurrentSongChanged;
            await Load();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e) => player.CurrentSongChanged -= Player_CurrentSongChanged;

        private async void Player_CurrentSongChanged(object? sender, Song? song) => await Load();

        /// <summary>Loads the shown tab for the playing song, unless it has that already. The other tab waits until it is opened.</summary>
        private async Task Load()
        {
            var tab = Shown;
            var song = player.CurrentSong;
            if (song == null)
            {
                tab.Version++;
                tab.Key = null;
                tab.List.Load([]);
                tab.Table.ShowMessage(player.CurrentStation != null
                    ? "Related music isn't available for radio."
                    : "Play a song to see related music.");
                UpdateButtons();
                return;
            }
            var key = tab.KeyOf(song);
            if (tab.Key == key)
            {
                return;
            }
            tab.Key = key;
            int version = ++tab.Version;
            tab.List.Load([]);
            tab.Table.ShowLoading("Loading\u2026");
            UpdateButtons();
            try
            {
                var songs = await tab.Fetch(song);
                if (version != tab.Version)
                {
                    return; // Another song started in the meantime.
                }
                tab.List.Load(songs);
                tab.Table.ClearMessage();
            }
            catch (Exception ex)
            {
                if (version != tab.Version)
                {
                    return;
                }
                tab.Key = null;
                tab.Table.ShowMessage(App.DescribeError(ex), "Retry", async () => await Load());
            }
            UpdateButtons();
        }

        private void UpdateButtons() => PlayAllButton.IsEnabled = AddAllButton.IsEnabled = Shown.List.Songs.Count > 0;

        private async void ViewSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
        {
            // Also raised while the page is still being built.
            if (similar == null || top == null)
            {
                return;
            }
            similar.Table.Visibility = Shown == similar ? Visibility.Visible : Visibility.Collapsed;
            top.Table.Visibility = Shown == top ? Visibility.Visible : Visibility.Collapsed;
            if (IsLoaded)
            {
                Motion.Enter(Shown.Table, Shown == top ? Motion.TabOffset : -Motion.TabOffset);
            }
            UpdateButtons();
            await Load();
        }

        private void PlayAllButton_Click(object sender, RoutedEventArgs e) => player.PlayNow(Shown.List.Songs);

        private void AddAllButton_Click(object sender, RoutedEventArgs e) => player.Enqueue(Shown.List.Songs);

        private void SimilarGridTable_RowDoubleTapped(object sender, RowEvent e) => Similar.PlayCommand.Execute((Song)e.Item);

        private void TopGridTable_RowDoubleTapped(object sender, RowEvent e) => Top.PlayCommand.Execute((Song)e.Item);

        private FlyoutBase SimilarGridTable_RowRightTapped(object sender, RowEvent e) => SongMenu.Create(Similar, (Song)e.Item, this);

        private FlyoutBase TopGridTable_RowRightTapped(object sender, RowEvent e) => SongMenu.Create(Top, (Song)e.Item, this);
    }
}
