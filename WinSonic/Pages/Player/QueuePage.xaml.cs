using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using System.Collections.Generic;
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
        private readonly DispatcherTimer undoTimer = new() { Interval = TimeSpan.FromSeconds(10) };
        private QueueSnapshot? cleared;

        public QueuePage()
        {
            InitializeComponent();
            QueueGridTable.Columns = new List<GridTableColumn> {
                // First, like in the song tables.
                new GridTableColumn("", new GridLength(36, GridUnitType.Pixel), item => IsPlaying(item) ? SongTable.NowPlayingGlyph : null)
                {
                    IsIcon = true,
                    Description = item => IsPlaying(item) ? "Now playing" : null,
                },
                GridTableColumn.For<QueueRow>("#", new GridLength(50, GridUnitType.Pixel), row => row.Position.ToString()),
                GridTableColumn.For<QueueRow>("Title", new GridLength(1, GridUnitType.Star), row => row.Song.Title),
                GridTableColumn.For<QueueRow>("Artist", new GridLength(1, GridUnitType.Star), row => row.Song.Artist),
                GridTableColumn.For<QueueRow>("Album", new GridLength(1, GridUnitType.Star), row => row.Song.Album),
            };
            // By position: the queue can hold the same song twice.
            QueueGridTable.IsCurrent = IsPlaying;
            undoTimer.Tick += (_, _) => HideUndo();
        }

        private bool IsPlaying(object item) => ((QueueRow)item).Index == player.CurrentIndex;

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            player.QueueChanged += Player_QueueChanged;
            player.CurrentSongChanged += Player_CurrentSongChanged;
            ListSongs();
            // Start at the playing song, not at the top of a long queue.
            if (QueueGridTable.ItemsSource is List<QueueRow> rows && player.CurrentIndex is int current && current >= 0 && current < rows.Count)
            {
                QueueGridTable.ScrollTo(rows[current]);
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            player.QueueChanged -= Player_QueueChanged;
            player.CurrentSongChanged -= Player_CurrentSongChanged;
            undoTimer.Stop();
        }

        private void Player_QueueChanged(object? sender, EventArgs e) => ListSongs();

        private void Player_CurrentSongChanged(object? sender, Song? song) => QueueGridTable.RefreshRows();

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

        private static List<int> Indices(IEnumerable<object> rows) => [.. rows.Select(row => ((QueueRow)row).Index)];

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            if (player.Queue.Count == 0)
            {
                return;
            }
            cleared = player.TakeSnapshot();
            player.Clear();
            UndoInfoBar.IsOpen = true;
            undoTimer.Start();
        }

        private void UndoButton_Click(object sender, RoutedEventArgs e)
        {
            if (cleared != null)
            {
                player.Restore(cleared);
            }
            HideUndo();
        }

        private void HideUndo()
        {
            undoTimer.Stop();
            UndoInfoBar.IsOpen = false;
            cleared = null;
        }

        private void ShuffleButton_Click(object sender, RoutedEventArgs e)
        {
            player.ShuffleUpcoming();
        }

        private FlyoutBase QueueGridTable_RowRightTapped(object sender, RowEvent e)
        {
            return QueueMenu.Create(Indices(QueueGridTable.SelectedItems));
        }

        private void QueueGridTable_RowDoubleTapped(object sender, RowEvent e)
        {
            player.PlayAt(((QueueRow)e.Item).Index);
        }

        private void QueueGridTable_RowsReordered(object? sender, IReadOnlyList<object> rows)
        {
            player.Reorder(Indices(rows));
        }

        private void QueueGridTable_DeleteRequested(object? sender, IReadOnlyList<object> rows)
        {
            player.Remove(Indices(rows));
        }
    }
}
