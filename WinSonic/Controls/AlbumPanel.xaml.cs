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
        /// <summary>Only covers, side by side.</summary>
        BareCovers,
        /// <summary>A row for each album.</summary>
        Rows,
    }

    /// <summary>A panel of the home page with the start of an album list. It loads itself, and says so if that fails.</summary>
    public sealed partial class AlbumPanel : UserControl
    {
        private const double RowHeight = 46;
        private const double RowSpacing = 4;
        // What the panel has around the albums: its title, the gap below that, and its padding and border.
        private const double FrameHeight = 32 + 8 + 24 + 2;

        private readonly ObservableCollection<AlbumTile> shown = [];
        private List<AlbumTile> tiles = [];
        // Counts loads, so that an older one that answers late is dropped.
        private int loads;
        private AlbumPanelLook look;
        private int maxTiles = int.MaxValue;
        private int columns = 4;

        public AlbumPanel()
        {
            InitializeComponent();
            Tiles.ItemsSource = shown;
            Ratings.Changed += (_, change) => tiles.ForEach(tile => change.ApplyTo(tile.Album));
        }

        public static Visibility ShowIfAny(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>How high a panel is with this many rows of albums.</summary>
        public static double GetHeight(int rows) => FrameHeight + rows * (RowHeight + RowSpacing) - RowSpacing;

        /// <summary>How many rows of albums fit in a panel of this height.</summary>
        public static int GetRows(double height) => (int)((GetAreaHeight(height) + RowSpacing) / (RowHeight + RowSpacing));

        /// <summary>How much of a panel's height is there for the albums.</summary>
        public static double GetAreaHeight(double height) => height - FrameHeight;

        public static Visibility ShowIfNone(string text) => text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;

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
                string name = value == AlbumPanelLook.BareCovers ? "BareCover" : "Row";
                Tiles.ItemTemplate = (DataTemplate)Resources[name + "Template"];
                Tiles.ItemsPanel = (ItemsPanelTemplate)Resources[name + "PanelTemplate"];
                Area.MinHeight = value == AlbumPanelLook.Rows ? GetAreaHeight(GetHeight(5)) : 120;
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

        /// <summary>How many bare covers are side by side.</summary>
        public int Columns
        {
            get => columns;
            set
            {
                columns = value;
                if (look == AlbumPanelLook.BareCovers && Tiles.ItemsPanelRoot is TilePanel panel && panel.Columns != value)
                {
                    panel.Columns = value;
                }
            }
        }

        /// <summary>The width that the albums share.</summary>
        public double AreaWidth => Area.ActualWidth;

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
            Columns = columns; // There was no panel to give it to before the first layout.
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
            && pair.First.Album.Rating == pair.Second.Album.Rating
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
