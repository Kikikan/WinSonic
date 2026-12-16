using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.Player;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages.Player
{
    /// <summary>
    /// The play queue. It shows <see cref="PlayerService.Queue"/> and follows its changes while the page is open.
    /// </summary>
    public sealed partial class QueuePage : Page
    {
        private readonly PlayerService player = App.Current.Player;
        private string RepeatGlyph => player.RepeatMode switch
        {
            RepeatMode.ALL => "\uE8EE",
            RepeatMode.ONE => "\uE8ED",
            _ => "\uF5E7",
        };
        private bool? RepeatChecked => player.RepeatMode != RepeatMode.OFF;

        public QueuePage()
        {
            InitializeComponent();
            QueueGridTable.Columns = [
                GridTableColumn.For<QueueRow>("#", new GridLength(60, GridUnitType.Pixel), row => row.Position.ToString()),
                GridTableColumn.For<QueueRow>("Title", new GridLength(1, GridUnitType.Star), row => row.Song.Title),
                GridTableColumn.For<QueueRow>("Artist", new GridLength(1, GridUnitType.Star), row => row.Song.Artist),
                GridTableColumn.For<QueueRow>("Album", new GridLength(1, GridUnitType.Star), row => row.Song.Album),
            ];
            QueueGridTable.Highlight = item => ((QueueRow)item).Index == player.CurrentIndex;
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            player.QueueChanged += Player_QueueChanged;
            player.CurrentSongChanged += Player_CurrentSongChanged;
            ListSongs();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            player.QueueChanged -= Player_QueueChanged;
            player.CurrentSongChanged -= Player_CurrentSongChanged;
        }

        private void Player_QueueChanged(object? sender, EventArgs e) => ListSongs();

        private void Player_CurrentSongChanged(object? sender, Song? song) => HighlightCurrentSong();

        /// <summary>
        /// A queue row. The queue can hold the same song twice, so rows are told apart by position;
        /// they are rebuilt whenever the queue changes, so positions stay correct.
        /// </summary>
        private sealed record QueueRow(int Index, Song Song)
        {
            public int Position => Index + 1;
        }

        private void ListSongs()
        {
            QueueGridTable.ItemsSource = player.Queue.Select((song, i) => new QueueRow(i, song)).ToList();
        }

        private void HighlightCurrentSong() => QueueGridTable.RefreshHighlights();

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            player.Clear();
        }

        private void ShuffleButton_Click(object sender, RoutedEventArgs e)
        {
            // TODO: shuffle is not implemented yet; the button is hidden until it is.
        }

        private CommandBarFlyout QueueGridTable_RowRightTapped(object sender, RowEvent e)
        {
            return QueueSongCommandBarFlyout.Create(((QueueRow)e.Item).Index);
        }

        private void QueueGridTable_RowTapped(object sender, RowEvent e)
        {
            player.PlayAt(((QueueRow)e.Item).Index);
        }

        private void RepeatButton_Click(object sender, RoutedEventArgs e)
        {
            player.RepeatMode = player.RepeatMode switch
            {
                RepeatMode.OFF => RepeatMode.ALL,
                RepeatMode.ALL => RepeatMode.ONE,
                _ => RepeatMode.OFF,
            };
            RepeatButton.IsChecked = RepeatChecked;
            ((FontIcon)RepeatButton.Icon).Glyph = RepeatGlyph;
        }
    }
}
