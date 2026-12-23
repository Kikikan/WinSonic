using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Model.Api;
using WinSonic.ViewModel;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    public enum AlbumPanelLook
    {
        /// <summary>Covers with title and artist, five across.</summary>
        Covers,
        /// <summary>Only covers, four across.</summary>
        BareCovers,
        /// <summary>A row for each album.</summary>
        Rows,
    }

    /// <summary>A panel of the home page with the start of an album list. It loads itself, and says so if that fails.</summary>
    public sealed partial class AlbumPanel : UserControl
    {
        // As high as five rows, so that a short list or a message leaves the panels beside it their room.
        private const double RowsHeight = 5 * 46 + 4 * 4;

        private readonly ObservableCollection<AlbumTile> shown = [];
        private List<AlbumTile> tiles = [];
        // Counts loads, so that an older one that answers late is dropped.
        private int loads;
        private AlbumPanelLook look;
        private int maxTiles = int.MaxValue;
        private double maxTileWidth = double.PositiveInfinity;

        public AlbumPanel()
        {
            InitializeComponent();
            Tiles.ItemsSource = shown;
        }

        public string Title { get => TitleText.Text; set => TitleText.Text = value; }

        /// <summary>The buttons at the top right.</summary>
        public UIElement? Commands { get => CommandsPresenter.Content as UIElement; set => CommandsPresenter.Content = value; }

        public SubsonicApiHelper.AlbumListType List { get; set; }

        /// <summary>How many albums to load.</summary>
        public int Count { get; set; } = 5;

        public string EmptyText { get; set; } = "No albums yet";

        public AlbumPanelLook Look
        {
            get => look;
            set
            {
                look = value;
                string name = value switch
                {
                    AlbumPanelLook.Covers => "Cover",
                    AlbumPanelLook.BareCovers => "BareCover",
                    _ => "Row",
                };
                Tiles.ItemTemplate = (DataTemplate)Resources[name + "Template"];
                Tiles.ItemsPanel = (ItemsPanelTemplate)Resources[name + "PanelTemplate"];
                Area.MinHeight = value == AlbumPanelLook.Rows ? RowsHeight : 120;
            }
        }

        /// <summary>How many of the loaded albums to show.</summary>
        public int MaxTiles
        {
            get => maxTiles;
            set
            {
                if (maxTiles != value)
                {
                    maxTiles = value;
                    ShowTiles();
                }
            }
        }

        public double MaxTileWidth
        {
            get => maxTileWidth;
            set
            {
                maxTileWidth = value;
                if (Tiles.ItemsPanelRoot is TilePanel panel)
                {
                    panel.MaxTileWidth = value;
                }
            }
        }

        /// <summary>The size that the albums, or the message in their place, take up.</summary>
        public Windows.Foundation.Size AreaSize => new(Area.ActualWidth, Area.ActualHeight);

        /// <summary>The loaded albums as the full list shows them.</summary>
        internal IReadOnlyList<InfoWithPicture> Pictures => tiles.Select(t => t.Picture).ToList();

        /// <summary>The albums' parts that move to another page and back.</summary>
        internal IReadOnlyList<AlbumParts> GetParts()
        {
            List<AlbumParts> parts = [];
            foreach (var tile in shown)
            {
                var container = Tiles.ContainerFromItem(tile);
                if (AlbumFlight.Find<Grid>(container, "Cover") is Grid cover)
                {
                    var info = AlbumFlight.Find<StackPanel>(container, "Info"); // Bare covers have none.
                    parts.Add(new(tile.Album, cover, cover.CornerRadius.TopLeft, tile.Picture.ListImage, info,
                        AlbumFlight.Find<TextBlock>(info, "TitleBlock"), AlbumFlight.Find<TextBlock>(info, "ArtistBlock"), [cover]));
                }
            }
            return parts;
        }

        public event EventHandler? AreaSizeChanged;

        /// <summary>An album was clicked, and should be opened.</summary>
        public event EventHandler<InfoWithPicture>? AlbumClick;

        private void Area_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            MaxTileWidth = maxTileWidth; // There was no panel to give it to before the first layout.
            AreaSizeChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Loads the list. What is shown stays until the new one is there.</summary>
        public async Task Load()
        {
            int load = ++loads;
            if (tiles.Count == 0)
            {
                ShowMessage("Loading…", loading: true);
            }
            try
            {
                var albums = await AlbumLists.Load(App.Current.RoamingSettings.ServerSettings.ActiveServers, List, Count);
                if (load != loads)
                {
                    return;
                }
                List<AlbumTile> loaded = [.. albums.Select(a => AlbumTile.Create(a, List))];
                if (!IsSame(loaded))
                {
                    tiles = loaded;
                    shown.Clear();
                    ShowTiles();
                }
                if (tiles.Count == 0)
                {
                    ShowMessage(EmptyText);
                }
                else
                {
                    MessagePanel.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                if (load == loads)
                {
                    tiles = [];
                    shown.Clear();
                    ShowMessage(App.DescribeError(ex), canRetry: true);
                }
            }
        }

        // Lists are often unchanged when the user comes back to the page; showing them again would make the covers flash.
        private bool IsSame(List<AlbumTile> loaded) => loaded.Count == tiles.Count && loaded.Zip(tiles).All(pair =>
            pair.First.Album.Server == pair.Second.Album.Server && pair.First.Album.Id == pair.Second.Album.Id
            && pair.First.Album.IsFavourite == pair.Second.Album.IsFavourite
            && pair.First.Name == pair.Second.Name && pair.First.Detail == pair.Second.Detail);

        private void ShowTiles()
        {
            int count = Math.Min(tiles.Count, maxTiles);
            while (shown.Count > count)
            {
                shown.RemoveAt(shown.Count - 1);
            }
            while (shown.Count < count)
            {
                shown.Add(tiles[shown.Count]);
            }
        }

        private void ShowMessage(string text, bool loading = false, bool canRetry = false)
        {
            LoadingRing.IsActive = loading;
            LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            MessageText.Text = text;
            RetryButton.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
            MessagePanel.Visibility = Visibility.Visible;
        }

        private async void RetryButton_Click(object sender, RoutedEventArgs e) => await Load();

        private void Tile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: AlbumTile tile })
            {
                AlbumClick?.Invoke(this, tile.Picture);
            }
        }

        private void Tile_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: AlbumTile tile } element && App.Current.Window?.NavFrame.Content is Page page)
            {
                var album = tile.Album;
                SongCollectionMenu.Create(album, album, () => SubsonicApiHelper.GetSongs(album), page, tile.Picture)
                    .ShowAt(element, new FlyoutShowOptions { Position = e.GetPosition(element) });
            }
        }
    }
}
