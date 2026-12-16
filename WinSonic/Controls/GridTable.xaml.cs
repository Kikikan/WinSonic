using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages.Control
{
    /// <summary>
    /// A sortable table backed by a virtualizing <see cref="ListView"/>.
    /// Row indices in the public API and in events are always the order rows were added in,
    /// regardless of the current sort order.
    /// </summary>
    public sealed partial class GridTable : UserControl
    {
        public List<(string, GridLength)> Columns { get; set; } = [];
        public bool CanReorder { get; set; } = true;
        public Dictionary<bool, IGridTableRowBrush> Colors { get; } = new()
        {
            { false, new NormalBrush() },
            { true, new AccentBrush() }
        };

        public int SelectedIndex
        {
            get => RowList.SelectedItem is GridTableRow row ? row.Index : _pendingSelectedIndex;
            set => Select(value);
        }

        public delegate void RowEventHandler(object sender, RowEvent e);
        public delegate CommandBarFlyout RowRightTapEventHandler(object sender, RowEvent e);

        public event RowEventHandler? SelectionChanged;
        public event RowEventHandler? RowTapped;
        public event RowEventHandler? RowDoubleTapped;
        public event RowRightTapEventHandler? RowRightTapped;

        private readonly List<GridTableRow> _rows = [];
        private readonly List<StackPanel> _headers = [];
        private int _orderByColumn = 0;
        private bool _ascending = true;
        private int _columnsVersion = 0;
        private int _pendingSelectedIndex = -1;

        public GridTable()
        {
            InitializeComponent();
            // ListViewItem handles pointer input itself (for selection) and marks these events as handled,
            // so handlers attached with += never run. handledEventsToo makes them run anyway.
            RowList.AddHandler(TappedEvent, new TappedEventHandler(RowList_Tapped), true);
            RowList.AddHandler(DoubleTappedEvent, new DoubleTappedEventHandler(RowList_DoubleTapped), true);
            RowList.AddHandler(RightTappedEvent, new RightTappedEventHandler(RowList_RightTapped), true);
        }

        public Dictionary<string, string?> GetRow(int index)
        {
            return _rows[index].Content;
        }

        public void AddRow(Dictionary<string, string?> content, bool highlighted = false)
        {
            _rows.Add(new GridTableRow(_rows.Count, content, highlighted));
        }

        public void RemoveRow(int index)
        {
            _rows.RemoveAt(index);
            for (int i = index; i < _rows.Count; i++)
            {
                _rows[i].Index = i;
            }
        }

        public void Clear()
        {
            _rows.Clear();
            _pendingSelectedIndex = -1;
        }

        public bool IsHighlighted(int index)
        {
            return index >= 0 && index < _rows.Count && _rows[index].Highlighted;
        }

        /// <summary>Highlights a row (accent background), e.g. a favourite or the playing song.</summary>
        public void SetHighlighted(int index, bool highlighted)
        {
            if (index < 0 || index >= _rows.Count)
            {
                return;
            }
            var row = _rows[index];
            row.Highlighted = highlighted;
            if (RowList.ContainerFromItem(row) is ListViewItem container)
            {
                container.Background = Colors[highlighted].Fill;
            }
        }

        public void ClearHighlights()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Highlighted)
                {
                    SetHighlighted(i, false);
                }
            }
        }

        /// <summary>Applies added/removed rows, column and sort changes to the UI.</summary>
        public void ShowContent()
        {
            int selected = SelectedIndex;
            BuildHeaders();
            _columnsVersion++;

            IEnumerable<GridTableRow> ordered = _rows;
            if (CanReorder && _orderByColumn < Columns.Count)
            {
                string key = Columns[_orderByColumn].Item1;
                Func<GridTableRow, string> keySelector = r => r.Content.GetValueOrDefault(key) ?? "";
                ordered = _ascending
                    ? _rows.OrderBy(keySelector, StringComparer.CurrentCultureIgnoreCase)
                    : _rows.OrderByDescending(keySelector, StringComparer.CurrentCultureIgnoreCase);
            }
            RowList.ItemsSource = ordered.ToList();
            Select(selected);
        }

        private void Select(int index)
        {
            if (index < 0 || index >= _rows.Count)
            {
                _pendingSelectedIndex = -1;
                RowList.SelectedItem = null;
                return;
            }
            if (RowList.ItemsSource is not List<GridTableRow> items || !items.Contains(_rows[index]))
            {
                // Not shown yet: applied by the next ShowContent.
                _pendingSelectedIndex = index;
                return;
            }
            _pendingSelectedIndex = -1;
            RowList.SelectedItem = _rows[index];
            RowList.ScrollIntoView(_rows[index]);
        }

        private void BuildHeaders()
        {
            _headers.Clear();
            HeaderGrid.Children.Clear();
            HeaderGrid.ColumnDefinitions.Clear();
            for (int i = 0; i < Columns.Count; i++)
            {
                HeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = Columns[i].Item2 });
                var header = new StackPanel { Orientation = Orientation.Horizontal, Tag = i, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
                header.Children.Add(new TextBlock { Text = Columns[i].Item1, Padding = new Thickness(10) });
                header.PointerEntered += OnHeaderHover;
                header.PointerExited += OnHeaderHoverExit;
                header.Tapped += OnHeaderTap;
                if (i == _orderByColumn && CanReorder)
                {
                    header.Children.Add(new FontIcon { Glyph = _ascending ? "" : "" });
                }
                Grid.SetColumn(header, i);
                HeaderGrid.Children.Add(header);
                _headers.Add(header);
            }
        }

        private void OnHeaderHover(object sender, PointerRoutedEventArgs e)
        {
            if (sender is StackPanel header && CanReorder && (int)header.Tag != _orderByColumn && header.Children.Count == 1)
            {
                header.Children.Add(new FontIcon
                {
                    Glyph = "",
                    Foreground = new SolidColorBrush(Color.FromArgb(100, 100, 100, 100))
                });
            }
        }

        private void OnHeaderHoverExit(object sender, PointerRoutedEventArgs e)
        {
            if (sender is StackPanel header && (int)header.Tag != _orderByColumn && header.Children.Count > 1)
            {
                header.Children.RemoveAt(1);
            }
        }

        private void OnHeaderTap(object sender, TappedRoutedEventArgs e)
        {
            if (sender is StackPanel header && CanReorder)
            {
                int column = (int)header.Tag;
                _ascending = column != _orderByColumn || !_ascending;
                _orderByColumn = column;
                ShowContent();
            }
        }

        private void RowList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue || args.Item is not GridTableRow row || args.ItemContainer is not ListViewItem container)
            {
                return;
            }

            if (container.ContentTemplateRoot is Grid grid)
            {
                if (grid.Tag is not int version || version != _columnsVersion)
                {
                    grid.Children.Clear();
                    grid.ColumnDefinitions.Clear();
                    for (int j = 0; j < Columns.Count; j++)
                    {
                        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Columns[j].Item2 });
                        var text = new TextBlock
                        {
                            Padding = new Thickness(10, 8, 10, 8),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            VerticalAlignment = VerticalAlignment.Center,
                        };
                        Grid.SetColumn(text, j);
                        grid.Children.Add(text);
                    }
                    grid.Tag = _columnsVersion;
                }
                for (int j = 0; j < Columns.Count; j++)
                {
                    ((TextBlock)grid.Children[j]).Text = row.Content.GetValueOrDefault(Columns[j].Item1);
                }
            }

            container.Background = Colors[row.Highlighted].Fill;
            // What screen readers announce for the row (and how UI tests find it), e.g. "Song title, Artist, Album, 3:05".
            AutomationProperties.SetName(container, string.Join(", ", Columns
                .Select(c => row.Content.GetValueOrDefault(c.Item1))
                .Where(text => !string.IsNullOrEmpty(text))));
        }

        /// <summary>The row under the element that raised an input event: walks up to its ListViewItem.</summary>
        private GridTableRow? RowFromSource(object source)
        {
            var element = source as DependencyObject;
            while (element != null && element is not ListViewItem)
            {
                element = VisualTreeHelper.GetParent(element);
            }
            return element is ListViewItem container ? RowList.ItemFromContainer(container) as GridTableRow : null;
        }

        private void RowList_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (RowFromSource(e.OriginalSource) is GridTableRow row)
            {
                RowTapped?.Invoke(this, new RowEvent(row.Index));
            }
        }

        private void RowList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (RowFromSource(e.OriginalSource) is GridTableRow row)
            {
                RowDoubleTapped?.Invoke(this, new RowEvent(row.Index));
            }
        }

        private void RowList_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (RowFromSource(e.OriginalSource) is GridTableRow row && RowList.ContainerFromItem(row) is ListViewItem container)
            {
                RowList.SelectedItem = row;
                var flyout = RowRightTapped?.Invoke(this, new RowEvent(row.Index));
                flyout?.ShowAt(container, new FlyoutShowOptions
                {
                    ShowMode = FlyoutShowMode.TransientWithDismissOnPointerMoveAway,
                    Position = e.GetPosition(container),
                    Placement = FlyoutPlacementMode.RightEdgeAlignedTop
                });
            }
        }

        private void RowList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RowList.SelectedItem is GridTableRow row)
            {
                SelectionChanged?.Invoke(this, new RowEvent(row.Index));
            }
        }

        private void RowList_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!e.Handled && e.Key == Windows.System.VirtualKey.Enter && RowList.SelectedItem is GridTableRow row)
            {
                RowDoubleTapped?.Invoke(this, new RowEvent(row.Index));
                e.Handled = true;
            }
        }

        private sealed class GridTableRow(int index, Dictionary<string, string?> content, bool highlighted)
        {
            public int Index { get; set; } = index;
            public Dictionary<string, string?> Content { get; } = content;
            public bool Highlighted { get; set; } = highlighted;
        }
    }

    public sealed class RowEvent(int index)
    {
        public int Index { get; private set; } = index;
    }

    public interface IGridTableRowBrush
    {
        Brush Fill { get; }
    }

    public sealed class NormalBrush : IGridTableRowBrush
    {
        public Brush Fill { get; } = (Brush)Application.Current.Resources["SubtleFillColorTransparentBrush"];
    }

    public sealed class AccentBrush : IGridTableRowBrush
    {
        public Brush Fill { get => new SolidColorBrush((Color)(GetAppTheme() == ElementTheme.Dark ? Application.Current.Resources["SystemAccentColorDark2"] : Application.Current.Resources["SystemAccentColorLight1"])); }

        private static ElementTheme GetAppTheme()
        {
            if (Application.Current is App app && app.Window?.Content is FrameworkElement rootElement)
            {
                return rootElement.ActualTheme;
            }
            return ElementTheme.Default;
        }
    }
}
