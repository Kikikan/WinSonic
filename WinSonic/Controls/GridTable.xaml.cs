using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Windows.UI;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages.Control
{
    /// <summary>
    /// A column of a <see cref="GridTable"/>: its header, width, the text it shows for an item,
    /// and optionally what it sorts by (the text, if not given).
    /// </summary>
    public sealed record GridTableColumn(string Header, GridLength Width, Func<object, string?> Text, Func<object, object?>? SortKey = null)
    {
        /// <summary>A column for items of type <typeparamref name="T"/>.</summary>
        public static GridTableColumn For<T>(string header, GridLength width, Func<T, string?> text, Func<T, object?>? sortKey = null) =>
            new(header, width, item => text((T)item), sortKey == null ? null : item => sortKey((T)item));
    }

    /// <summary>
    /// A sortable table of items, backed by a virtualizing <see cref="ListView"/>. Give it columns and
    /// <see cref="ItemsSource"/>; its events report the item a row shows.
    /// </summary>
    public sealed partial class GridTable : UserControl
    {
        public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
            nameof(ItemsSource), typeof(IEnumerable), typeof(GridTable),
            new PropertyMetadata(null, (d, _) => ((GridTable)d).ShowItems()));

        /// <summary>The items to show. Setting it again (e.g. a new list from a view model) redraws the table.</summary>
        public IEnumerable? ItemsSource
        {
            get => (IEnumerable?)GetValue(ItemsSourceProperty);
            set => SetValue(ItemsSourceProperty, value);
        }

        private IReadOnlyList<GridTableColumn> _columns = [];
        public IReadOnlyList<GridTableColumn> Columns
        {
            get => _columns;
            set { _columns = value; _columnsVersion++; ShowItems(); }
        }

        /// <summary>Whether clicking a header sorts by that column.</summary>
        public bool CanReorder { get; set; } = true;

        /// <summary>Which items get the accent background, e.g. favourites or the playing song.</summary>
        public Func<object, bool>? Highlight { get; set; }

        public object? SelectedItem
        {
            get => RowList.SelectedItem ?? _pendingSelection;
            set => Select(value);
        }

        public delegate void RowEventHandler(object sender, RowEvent e);
        public delegate CommandBarFlyout? RowRightTapEventHandler(object sender, RowEvent e);

        public event RowEventHandler? SelectionChanged;
        public event RowEventHandler? RowTapped;
        public event RowEventHandler? RowDoubleTapped;
        public event RowRightTapEventHandler? RowRightTapped;

        private static readonly IGridTableRowBrush NormalRow = new NormalBrush();
        private static readonly IGridTableRowBrush HighlightedRow = new AccentBrush();
        private int _orderByColumn = 0;
        private bool _ascending = true;
        private int _columnsVersion = 0;
        private object? _pendingSelection;

        public GridTable()
        {
            InitializeComponent();
            // ListViewItem handles pointer input itself (for selection) and marks these events as handled,
            // so handlers attached with += never run. handledEventsToo makes them run anyway.
            RowList.AddHandler(TappedEvent, new TappedEventHandler(RowList_Tapped), true);
            RowList.AddHandler(DoubleTappedEvent, new DoubleTappedEventHandler(RowList_DoubleTapped), true);
            RowList.AddHandler(RightTappedEvent, new RightTappedEventHandler(RowList_RightTapped), true);
        }

        /// <summary>Redraws one item's row, after the item changed (e.g. it was favourited).</summary>
        public void Refresh(object item)
        {
            if (RowList.ContainerFromItem(item) is ListViewItem container)
            {
                Draw(container, item);
            }
        }

        /// <summary>Re-evaluates <see cref="Highlight"/> for the rows on screen.</summary>
        public void RefreshHighlights()
        {
            foreach (var item in RowList.Items)
            {
                if (RowList.ContainerFromItem(item) is ListViewItem container)
                {
                    container.Background = (Highlight?.Invoke(item) == true ? HighlightedRow : NormalRow).Fill;
                }
            }
        }

        private void ShowItems()
        {
            var selected = SelectedItem;
            BuildHeaders();
            var items = ItemsSource?.Cast<object>() ?? [];
            if (CanReorder && _orderByColumn < Columns.Count)
            {
                var column = Columns[_orderByColumn];
                var key = column.SortKey ?? column.Text;
                items = _ascending
                    ? items.OrderBy(key, SortComparer.Instance)
                    : items.OrderByDescending(key, SortComparer.Instance);
            }
            RowList.ItemsSource = items.ToList();
            Select(selected);
        }

        private void Select(object? item)
        {
            if (item == null)
            {
                _pendingSelection = null;
                RowList.SelectedItem = null;
                return;
            }
            if (RowList.ItemsSource is not List<object> shown || !shown.Contains(item))
            {
                // Not shown yet: selected once ItemsSource contains it.
                _pendingSelection = item;
                return;
            }
            _pendingSelection = null;
            RowList.SelectedItem = item;
            RowList.ScrollIntoView(item);
        }

        private void BuildHeaders()
        {
            HeaderGrid.Children.Clear();
            HeaderGrid.ColumnDefinitions.Clear();
            for (int i = 0; i < Columns.Count; i++)
            {
                HeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = Columns[i].Width });
                var header = new StackPanel { Orientation = Orientation.Horizontal, Tag = i, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
                header.Children.Add(new TextBlock { Text = Columns[i].Header, Padding = new Thickness(10) });
                header.PointerEntered += OnHeaderHover;
                header.PointerExited += OnHeaderHoverExit;
                header.Tapped += OnHeaderTap;
                if (i == _orderByColumn && CanReorder)
                {
                    header.Children.Add(new FontIcon { Glyph = _ascending ? "" : "" });
                }
                Grid.SetColumn(header, i);
                HeaderGrid.Children.Add(header);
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
                ShowItems();
            }
        }

        private void RowList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (!args.InRecycleQueue && args.ItemContainer is ListViewItem container)
            {
                Draw(container, args.Item);
            }
        }

        private void Draw(ListViewItem container, object item)
        {
            if (container.ContentTemplateRoot is Grid grid)
            {
                if (grid.Tag is not int version || version != _columnsVersion)
                {
                    grid.Children.Clear();
                    grid.ColumnDefinitions.Clear();
                    for (int j = 0; j < Columns.Count; j++)
                    {
                        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Columns[j].Width });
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
                    ((TextBlock)grid.Children[j]).Text = Columns[j].Text(item);
                }
            }

            container.Background = (Highlight?.Invoke(item) == true ? HighlightedRow : NormalRow).Fill;
            // What screen readers announce for the row (and how UI tests find it), e.g. "Song title, Artist, Album, 3:05".
            AutomationProperties.SetName(container, string.Join(", ", Columns
                .Select(c => c.Text(item))
                .Where(text => !string.IsNullOrEmpty(text))));
        }

        /// <summary>The item of the row under the element that raised an input event.</summary>
        private object? ItemFromSource(object source)
        {
            var element = source as DependencyObject;
            while (element != null && element is not ListViewItem)
            {
                element = VisualTreeHelper.GetParent(element);
            }
            return element is ListViewItem container ? RowList.ItemFromContainer(container) : null;
        }

        private void RowList_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (ItemFromSource(e.OriginalSource) is object item)
            {
                RowTapped?.Invoke(this, new RowEvent(item));
            }
        }

        private void RowList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (ItemFromSource(e.OriginalSource) is object item)
            {
                RowDoubleTapped?.Invoke(this, new RowEvent(item));
            }
        }

        private void RowList_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (ItemFromSource(e.OriginalSource) is object item && RowList.ContainerFromItem(item) is ListViewItem container)
            {
                RowList.SelectedItem = item;
                var flyout = RowRightTapped?.Invoke(this, new RowEvent(item));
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
            if (RowList.SelectedItem is object item)
            {
                SelectionChanged?.Invoke(this, new RowEvent(item));
            }
        }

        private void RowList_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!e.Handled && e.Key == Windows.System.VirtualKey.Enter && RowList.SelectedItem is object item)
            {
                RowDoubleTapped?.Invoke(this, new RowEvent(item));
                e.Handled = true;
            }
        }

        /// <summary>Text sorts case-insensitively in the user's language; numbers and durations by value.</summary>
        private sealed class SortComparer : IComparer<object?>
        {
            public static readonly SortComparer Instance = new();

            public int Compare(object? x, object? y) => (x, y) switch
            {
                (null, null) => 0,
                (null, _) => -1,
                (_, null) => 1,
                (string a, string b) => string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase),
                (IComparable a, _) when a.GetType() == y.GetType() => a.CompareTo(y),
                _ => string.Compare(x.ToString(), y.ToString(), StringComparison.CurrentCultureIgnoreCase),
            };
        }
    }

    /// <summary>A row event: the item the row shows.</summary>
    public sealed class RowEvent(object item)
    {
        public object Item { get; } = item;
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
