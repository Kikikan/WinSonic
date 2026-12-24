using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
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
        /// <summary>The column shows an icon: <see cref="Text"/> returns a glyph.</summary>
        public bool IsIcon { get; init; }

        /// <summary>
        /// What the cell means, in words: its tooltip, and what screen readers announce for an icon (e.g. "Favourite").
        /// Icons without a description are left out of the row's name.
        /// </summary>
        public Func<object, string?>? Description { get; init; }

        /// <summary>Clicking the cell does this instead of the row's click (e.g. toggling a favourite).</summary>
        public Action<object>? Click { get; init; }

        /// <summary>Shows the cell faded, e.g. the outline heart of a song that isn't a favourite.</summary>
        public Func<object, bool>? Dimmed { get; init; }

        /// <summary>Makes the cells, if they are more than text. They must be <see cref="IGridTableCell"/>s.</summary>
        public Func<FrameworkElement>? CreateCell { get; init; }

        public bool Sortable { get; init; } = true;

        /// <summary>A column for items of type <typeparamref name="T"/>.</summary>
        public static GridTableColumn For<T>(string header, GridLength width, Func<T, string?> text, Func<T, object?>? sortKey = null) =>
            new(header, width, item => text((T)item), sortKey == null ? null : item => sortKey((T)item));
    }

    /// <summary>A cell that draws itself and may take clicks.</summary>
    public interface IGridTableCell
    {
        void Show(object item);
        /// <summary>The mouse came over the cell's row, or left it.</summary>
        void SetRowHovered(bool value);
        /// <summary>Whether taps on the cell are for the cell and not for the row.</summary>
        bool TakesInput(Microsoft.UI.Input.PointerDeviceType device);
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
            set
            {
                // Stays sorted by the same column, even if it moved.
                int sorted = _orderByColumn >= 0 && _orderByColumn < _columns.Count ? value.ToList().IndexOf(_columns[_orderByColumn]) : -1;
                if (sorted >= 0)
                {
                    _orderByColumn = sorted;
                }
                _columns = value;
                _columnsVersion++;
                ShowItems();
            }
        }

        /// <summary>Whether clicking a header sorts by that column.</summary>
        public bool CanSort { get; set; } = true;

        /// <summary>Whether rows can be dragged into a new order; see <see cref="RowsReordered"/>.</summary>
        public bool CanDragReorder
        {
            get => RowList.CanReorderItems;
            set { RowList.CanDragItems = value; RowList.CanReorderItems = value; RowList.AllowDrop = value; }
        }

        /// <summary>Whether several rows can be selected, with Ctrl and Shift.</summary>
        public bool AllowMultipleSelection
        {
            get => RowList.SelectionMode == ListViewSelectionMode.Extended;
            set => RowList.SelectionMode = value ? ListViewSelectionMode.Extended : ListViewSelectionMode.Single;
        }

        /// <summary>The row of the item that is playing: shown in the accent colour.</summary>
        public Func<object, bool>? IsCurrent { get; set; }

        /// <summary>What to say when there are no rows, e.g. "This playlist is empty."</summary>
        public string? EmptyText { get; set; }

        public object? SelectedItem
        {
            get => RowList.SelectedItem ?? _pendingSelection;
            set => Select(value);
        }

        public IReadOnlyList<object> SelectedItems => RowList.SelectedItems.ToList();

        public delegate void RowEventHandler(object sender, RowEvent e);
        public delegate FlyoutBase? RowRightTapEventHandler(object sender, RowEvent e);

        public event RowEventHandler? SelectionChanged;
        public event RowEventHandler? RowTapped;
        public event RowEventHandler? RowDoubleTapped;
        /// <summary>A row was right-clicked; return its menu. <see cref="SelectedItems"/> holds the rows it is for.</summary>
        public event RowRightTapEventHandler? RowRightTapped;
        /// <summary>The user dragged rows into a new order: all items, in that order.</summary>
        public event EventHandler<IReadOnlyList<object>>? RowsReordered;
        /// <summary>Delete was pressed with rows selected: the selected items.</summary>
        public event EventHandler<IReadOnlyList<object>>? DeleteRequested;

        private int _orderByColumn = 0;
        private bool _ascending = true;
        private int _columnsVersion = 0;
        private object? _pendingSelection;
        // Sorting more items than this takes long enough to be felt, so it happens in the background.
        private const int BackgroundSortSize = 1000;
        private ObservableCollection<object> _rows = [];
        private int _itemsVersion = 0;
        private bool _sorting;
        private bool _loading;
        private string? _message;
        private (string Label, Action Action)? _messageAction;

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

        /// <summary>The text of an item in a column, or null if its row isn't on screen.</summary>
        public TextBlock? GetCell(object item, int column) =>
            RowList.ContainerFromItem(item) is ListViewItem { ContentTemplateRoot: Grid grid } && column < grid.Children.Count
                ? grid.Children[column] as TextBlock : null;

        /// <summary>Redraws the rows on screen, e.g. after a different song started playing.</summary>
        public void RefreshRows()
        {
            // Only rows on screen (and a few around them) have containers: asking about every item is slow in large lists.
            foreach (var container in RowList.ItemsPanelRoot?.Children.OfType<ListViewItem>() ?? [])
            {
                if (RowList.IndexFromContainer(container) >= 0 && RowList.ItemFromContainer(container) is object item)
                {
                    Draw(container, item);
                }
            }
        }

        public void ScrollTo(object item) => RowList.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);

        /// <summary>Shows a spinner, with optional text such as "Loading songs… 1,500", instead of the rows.</summary>
        public void ShowLoading(string? text = null)
        {
            _loading = true;
            _message = text;
            _messageAction = null;
            UpdateMessage();
        }

        /// <summary>Shows a message instead of the rows, e.g. an error, with an optional button such as "Retry".</summary>
        public void ShowMessage(string text, string? actionLabel = null, Action? action = null)
        {
            _loading = false;
            _message = text;
            _messageAction = actionLabel != null && action != null ? (actionLabel, action) : null;
            UpdateMessage();
        }

        /// <summary>Shows the rows again (or <see cref="EmptyText"/> if there are none).</summary>
        public void ClearMessage()
        {
            _loading = false;
            _message = null;
            _messageAction = null;
            UpdateMessage();
        }

        private void UpdateMessage()
        {
            bool empty = RowList.Items.Count == 0;
            // Rows still being sorted are on their way, so the table isn't empty.
            bool loading = _loading || (empty && _sorting && _message == null);
            string? text = _message ?? (empty && !loading ? EmptyText : null);
            bool show = loading || text != null;
            MessagePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            RowList.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            LoadingRing.IsActive = loading;
            LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            MessageText.Text = text ?? "";
            MessageText.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
            MessageButton.Content = _messageAction?.Label;
            MessageButton.Visibility = _messageAction != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void MessageButton_Click(object sender, RoutedEventArgs e) => _messageAction?.Action();

        /// <summary>Shows the items in the chosen order. Large lists appear once they have been sorted.</summary>
        private async void ShowItems()
        {
            int version = ++_itemsVersion;
            BuildHeaders();
            object[] items = [.. ItemsSource?.Cast<object>() ?? []];
            _sorting = false;
            if (CanSort && _orderByColumn >= 0 && _orderByColumn < Columns.Count && Columns[_orderByColumn].Sortable)
            {
                var column = Columns[_orderByColumn];
                // Read here, on the UI thread: a column may use the page's state.
                var keys = Array.ConvertAll(items, new Converter<object, object?>(column.SortKey ?? column.Text));
                bool ascending = _ascending;
                if (items.Length > BackgroundSortSize)
                {
                    _sorting = true;
                    UpdateMessage();
                    var unsorted = items;
                    items = await Task.Run(() => Sort(unsorted, keys, ascending));
                    if (version != _itemsVersion)
                    {
                        return; // The items or the order changed meanwhile.
                    }
                    _sorting = false;
                }
                else
                {
                    items = Sort(items, keys, ascending);
                }
            }
            // Read only now, as the selection can change while sorting.
            var selected = _pendingSelection ?? RowList.SelectedItem;
            // An ObservableCollection, so the ListView can move rows when they are dragged.
            _rows = new ObservableCollection<object>(items);
            RowList.ItemsSource = _rows;
            Select(selected);
            UpdateMessage();
        }

        private static object[] Sort(object[] items, object?[] keys, bool ascending)
        {
            var positions = Enumerable.Range(0, items.Length);
            var sorted = ascending
                ? positions.OrderBy(i => keys[i], SortComparer.Instance)
                : positions.OrderByDescending(i => keys[i], SortComparer.Instance);
            return [.. sorted.Select(i => items[i])];
        }

        private void Select(object? item)
        {
            if (item == null)
            {
                _pendingSelection = null;
                RowList.SelectedItem = null;
                return;
            }
            if (!_rows.Contains(item))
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
            if (CanSort && (_orderByColumn < 0 || _orderByColumn >= Columns.Count || !Columns[_orderByColumn].Sortable))
            {
                _orderByColumn = Columns.ToList().FindIndex(c => c.Sortable);
            }
            HeaderGrid.Children.Clear();
            HeaderGrid.ColumnDefinitions.Clear();
            for (int i = 0; i < Columns.Count; i++)
            {
                var column = Columns[i];
                HeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = column.Width });
                var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                label.Children.Add(new TextBlock { Text = column.Header });
                if (CanSort && i == _orderByColumn)
                {
                    label.Children.Add(new FontIcon { Glyph = _ascending ? "" : "", FontSize = 12 });
                }
                FrameworkElement header;
                if (CanSort && column.Sortable)
                {
                    // A button, so headers can be reached with Tab, sorted with Enter, and are announced by screen readers.
                    var button = new Button
                    {
                        Content = label,
                        Tag = i,
                        Padding = new Thickness(10),
                        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                    };
                    AutomationProperties.SetName(button, i == _orderByColumn
                        ? $"{column.Header}, sorted {(_ascending ? "ascending" : "descending")}"
                        : $"Sort by {column.Header}");
                    button.Click += OnHeaderClick;
                    header = button;
                }
                else
                {
                    label.Margin = new Thickness(10);
                    header = label;
                }
                Grid.SetColumn(header, i);
                HeaderGrid.Children.Add(header);
            }
        }

        private void OnHeaderClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: int column })
            {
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

        private static Brush Resource(string key) => (Brush)Application.Current.Resources[key];

        private void Draw(ListViewItem container, object item)
        {
            bool current = IsCurrent?.Invoke(item) == true;
            if (container.ContentTemplateRoot is Grid grid)
            {
                if (grid.Tag is not int version || version != _columnsVersion)
                {
                    if (grid.Tag == null)
                    {
                        WatchPointer(container, grid);
                    }
                    grid.Children.Clear();
                    grid.ColumnDefinitions.Clear();
                    for (int j = 0; j < Columns.Count; j++)
                    {
                        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Columns[j].Width });
                        if (Columns[j].CreateCell is Func<FrameworkElement> create)
                        {
                            var custom = create();
                            Grid.SetColumn(custom, j);
                            grid.Children.Add(custom);
                            continue;
                        }
                        var text = new TextBlock
                        {
                            Tag = j,
                            Padding = new Thickness(10, 8, 10, 8),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            VerticalAlignment = VerticalAlignment.Center,
                        };
                        if (Columns[j].IsIcon)
                        {
                            text.FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
                            text.HorizontalAlignment = HorizontalAlignment.Center;
                            text.Padding = new Thickness(4, 8, 4, 8);
                        }
                        Grid.SetColumn(text, j);
                        grid.Children.Add(text);
                    }
                    grid.Tag = _columnsVersion;
                }
                for (int j = 0; j < Columns.Count; j++)
                {
                    var column = Columns[j];
                    if (grid.Children[j] is IGridTableCell custom)
                    {
                        custom.Show(item);
                        continue;
                    }
                    var cell = (TextBlock)grid.Children[j];
                    cell.Text = column.Text(item);
                    cell.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
                    if (current)
                    {
                        cell.Foreground = Resource("AccentTextFillColorPrimaryBrush");
                    }
                    else if (column.Dimmed?.Invoke(item) == true)
                    {
                        cell.Foreground = Resource("TextFillColorTertiaryBrush");
                    }
                    else
                    {
                        cell.ClearValue(TextBlock.ForegroundProperty);
                    }
                    ToolTipService.SetToolTip(cell, column.Description?.Invoke(item));
                }
            }

            // What screen readers announce for the row (and how UI tests find it), e.g. "Song title, Artist, Album, 3:05",
            // followed by what the icons mean, e.g. "Now playing, Favourite".
            var texts = Columns.Where(c => !c.IsIcon).Select(c => c.Text(item));
            var icons = Columns.Where(c => c.IsIcon && c.Description != null).Select(c => c.Description!(item));
            AutomationProperties.SetName(container, string.Join(", ", texts.Concat(icons).Where(t => !string.IsNullOrEmpty(t))));
        }

        private static void WatchPointer(ListViewItem container, Grid grid)
        {
            // handledEventsToo: the container handles these itself.
            container.AddHandler(PointerEnteredEvent, new PointerEventHandler((_, e) =>
                SetHovered(e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch)), true);
            container.AddHandler(PointerExitedEvent, new PointerEventHandler((_, _) => SetHovered(false)), true);
            container.AddHandler(PointerCanceledEvent, new PointerEventHandler((_, _) => SetHovered(false)), true);

            void SetHovered(bool value)
            {
                foreach (var cell in grid.Children.OfType<IGridTableCell>())
                {
                    cell.SetRowHovered(value);
                }
            }
        }

        /// <summary>Whether the element that raised an input event is in a cell that takes the input itself.</summary>
        private static bool IsForCell(object source, Microsoft.UI.Input.PointerDeviceType device)
        {
            for (var element = source as DependencyObject; element is not (null or ListViewItem); element = VisualTreeHelper.GetParent(element))
            {
                if (element is IGridTableCell cell)
                {
                    return cell.TakesInput(device);
                }
            }
            return false;
        }

        /// <summary>The row container under the element that raised an input event.</summary>
        private static ListViewItem? ContainerFromSource(object source)
        {
            var element = source as DependencyObject;
            while (element != null && element is not ListViewItem)
            {
                element = VisualTreeHelper.GetParent(element);
            }
            return element as ListViewItem;
        }

        /// <summary>The clickable column (e.g. the heart) under the element that raised an input event, if any.</summary>
        private GridTableColumn? ClickableColumnFromSource(object source) =>
            source is TextBlock { Tag: int j } && j < Columns.Count && Columns[j].Click != null ? Columns[j] : null;

        private void RowList_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (ContainerFromSource(e.OriginalSource) is not ListViewItem container
                || RowList.ItemFromContainer(container) is not object item)
            {
                return;
            }
            if (ClickableColumnFromSource(e.OriginalSource) is GridTableColumn column)
            {
                column.Click!(item);
                return;
            }
            if (IsForCell(e.OriginalSource, e.PointerDeviceType))
            {
                return;
            }
            RowTapped?.Invoke(this, new RowEvent(item));
        }

        private void RowList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (ClickableColumnFromSource(e.OriginalSource) == null && !IsForCell(e.OriginalSource, e.PointerDeviceType)
                && ContainerFromSource(e.OriginalSource) is ListViewItem container
                && RowList.ItemFromContainer(container) is object item)
            {
                RowDoubleTapped?.Invoke(this, new RowEvent(item));
            }
        }

        private void RowList_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (ContainerFromSource(e.OriginalSource) is not ListViewItem container
                || RowList.ItemFromContainer(container) is not object item)
            {
                return;
            }
            ShowMenu(container, item, e.GetPosition(container));
        }

        private void ShowMenu(ListViewItem container, object item, Windows.Foundation.Point position)
        {
            // Right-clicking one of several selected rows acts on all of them; any other row acts on its own.
            if (!container.IsSelected)
            {
                if (AllowMultipleSelection)
                {
                    RowList.SelectedItems.Clear();
                    RowList.SelectedItems.Add(item);
                }
                else
                {
                    // SelectedItems can't be changed in single selection mode.
                    RowList.SelectedItem = item;
                }
            }
            var flyout = RowRightTapped?.Invoke(this, new RowEvent(item));
            flyout?.ShowAt(container, new FlyoutShowOptions
            {
                ShowMode = FlyoutShowMode.Standard,
                Position = position,
            });
        }

        private void RowList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RowList.SelectedItem is object item)
            {
                _pendingSelection = null; // A newer choice than one still waiting to be shown.
                SelectionChanged?.Invoke(this, new RowEvent(item));
            }
        }

        private void RowList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
        {
            if (args.DropResult == DataPackageOperation.Move)
            {
                RowsReordered?.Invoke(this, RowList.Items.ToList());
            }
        }

        private void RowList_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Handled)
            {
                return;
            }
            bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if ((e.Key == Windows.System.VirtualKey.Application || (e.Key == Windows.System.VirtualKey.F10 && shift))
                && ContainerFromSource(e.OriginalSource) is ListViewItem focused && RowList.ItemFromContainer(focused) is object focusedItem)
            {
                ShowMenu(focused, focusedItem, new(24, focused.ActualHeight));
                e.Handled = true;
            }
            else if (e.Key == Windows.System.VirtualKey.Enter && RowList.SelectedItem is object item)
            {
                RowDoubleTapped?.Invoke(this, new RowEvent(item));
                e.Handled = true;
            }
            else if (e.Key == Windows.System.VirtualKey.Delete && DeleteRequested != null && RowList.SelectedItems.Count > 0)
            {
                DeleteRequested.Invoke(this, SelectedItems);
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
}
