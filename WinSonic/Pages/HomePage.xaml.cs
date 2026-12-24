using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;
using WinSonic.Player;
using WinSonic.ViewModels;

namespace WinSonic.Pages
{
    /// <summary>
    /// The first page: the player as a card, the start of some album lists, and random mixes, as a grid of six cards. The window's player bar is
    /// hidden while this page is open.
    /// </summary>
    public sealed partial class HomePage : Page
    {
        /// <summary>How the panels are arranged, by the page's width.</summary>
        private enum Arrangement { None, OneColumn, TwoColumns, Wide }

        private readonly PlayerService player = App.Current.Player;
        private readonly ServerSettingGroup servers = App.Current.RoamingSettings.ServerSettings;
        private Arrangement arrangement;
        private bool loaded;
        // The decades that have music, once they were asked for. Counts refreshes, so that an older answer is dropped.
        private Task<List<MusicDecade>>? decades;
        private int refreshes;
        // Where the last album was opened. It can be in several panels, and goes back to this one.
        private AlbumPanel? openedPanel;

        public HomePage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            AddedPanel.Title = AlbumListPage.GetTitle(AddedPanel.List);
            MostPlayedPanel.Title = AlbumListPage.GetTitle(MostPlayedPanel.List);
            RecentPanel.Title = AlbumListPage.GetTitle(RecentPanel.List);
            HighestRatedPanel.Title = AlbumListPage.GetTitle(HighestRatedPanel.List);
            foreach (var panel in (AlbumPanel[])[AddedPanel, MostPlayedPanel, RecentPanel, RandomPanel, HighestRatedPanel])
            {
                panel.AlbumClick += (_, album) =>
                {
                    openedPanel = panel;
                    App.Current.Window?.OpenItem(album.DetailsType, album);
                };
            }
            ShowDecades();
            Ratings.Changed += async (_, change) =>
            {
                if (change.IsAlbum && loaded)
                {
                    await HighestRatedPanel.Load();
                }
            };
            servers.ServerChanged += async (_, _) => await Refresh();
        }

        internal PlayerCard Player => Card;

        /// <summary>The parts of a list's albums that move to and from its own page.</summary>
        internal AlbumsView? GetAlbums(SubsonicApiHelper.AlbumListType list)
        {
            AlbumPanel[] panels = [AddedPanel, MostPlayedPanel, RecentPanel, HighestRatedPanel];
            return GetAlbums(panels.FirstOrDefault(p => p.List == list), [Content]);
        }

        /// <summary>The parts of the albums among which the last one was opened.</summary>
        internal AlbumsView? GetOpenedAlbums() => GetAlbums(openedPanel, []);

        private AlbumsView? GetAlbums(AlbumPanel? panel, UIElement[] rest) =>
            panel == null ? null : new(panel.Parent == ListsPanel ? Scroller : this, panel.GetParts(), rest);

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (!loaded)
            {
                loaded = true;
                await Refresh();
            }
            else if (!servers.ActiveServers.IsEmpty)
            {
                // What was played meanwhile. The random albums stay: the user may be coming back for one of them.
                await Task.WhenAll(MostPlayedPanel.Load(), RecentPanel.Load(), HighestRatedPanel.Load());
            }
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await Refresh();

        private async Task Refresh()
        {
            int refresh = ++refreshes;
            decades = null;
            ShowDecades();
            bool hasServer = !servers.ActiveServers.IsEmpty;
            Scroller.Visibility = AddedPanel.Visibility = hasServer ? Visibility.Visible : Visibility.Collapsed;
            NoServerPanel.Visibility = hasServer ? Visibility.Collapsed : Visibility.Visible;
            if (!hasServer)
            {
                return;
            }
            await Task.WhenAll(AddedPanel.Load(), MostPlayedPanel.Load(), RecentPanel.Load(), RandomPanel.Load(), HighestRatedPanel.Load());
            if (refresh == refreshes)
            {
                FindDecades(); // After what the user is looking at.
            }
        }

        private void AddServerButton_Click(object sender, RoutedEventArgs e) => App.Current.Window?.OpenSettings();

        private async void OtherAlbumsButton_Click(object sender, RoutedEventArgs e) => await RandomPanel.Load();

        private void SeeAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: AlbumPanel panel })
            {
                App.Current.Window?.OpenAlbumList(new(panel.List, panel.Pictures));
            }
        }

        private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            SetLayout(e.NewSize.Width switch
            {
                >= 840 => Arrangement.Wide,
                >= 520 => Arrangement.TwoColumns,
                _ => Arrangement.OneColumn,
            });
            FitCards(e.NewSize);
        }

        private void SetLayout(Arrangement value)
        {
            if (arrangement == value)
            {
                return;
            }
            arrangement = value;
            bool wide = value == Arrangement.Wide;
            Card.SetLayout(beside: wide, narrow: value == Arrangement.OneColumn);

            // Beside the card there, and scrolling with the other lists otherwise. The Tab key follows this order.
            Panel parent = wide ? FixedPanel : ListsPanel;
            if (RecentPanel.Parent != parent)
            {
                int index = wide ? 1 : 0;
                foreach (var panel in (AlbumPanel[])[RecentPanel, AddedPanel])
                {
                    ((Panel)panel.Parent).Children.Remove(panel);
                    parent.Children.Insert(index++, panel);
                }
            }

            if (wide)
            {
                Arrange(FixedPanel, 3, [Card, RecentPanel, AddedPanel]);
                Arrange(ListsPanel, 3, [MostPlayedPanel, HighestRatedPanel, RandomPanel]);
            }
            else
            {
                Arrange(FixedPanel, 1, [Card]);
                Arrange(ListsPanel, value == Arrangement.TwoColumns ? 2 : 1,
                    [RecentPanel, AddedPanel, MostPlayedPanel, HighestRatedPanel, RandomPanel]);
            }

            // Row by row, in equal columns. A last one that is alone in its row takes all of it.
            static void Arrange(Grid grid, int columns, FrameworkElement[] cards)
            {
                grid.ColumnDefinitions.Clear();
                grid.RowDefinitions.Clear();
                for (int i = 0; i < columns; i++)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                }
                for (int i = 0; i < cards.Length; i++)
                {
                    if (i % columns == 0)
                    {
                        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    }
                    Grid.SetRow(cards[i], i / columns);
                    Grid.SetColumn(cards[i], i % columns);
                    Grid.SetColumnSpan(cards[i], i == cards.Length - 1 ? columns - i % columns : 1);
                }
            }
        }

        /// <summary>
        /// Makes all six cards equally high, so that both rows fill the page, and shows as many albums as fit in them.
        /// </summary>
        private void FitCards(Windows.Foundation.Size page)
        {
            double height = 0;
            int rows = 5;
            if (arrangement == Arrangement.Wide)
            {
                // Without the page's title, the gaps and the space at its top and bottom.
                height = Math.Clamp((page.Height - TitleBlock.ActualHeight - 2 * 14 - 34) / 2,
                    AlbumPanel.GetHeight(5), AlbumPanel.GetHeight(MostPlayedPanel.Count));
                rows = AlbumPanel.GetRows(height);
            }
            // Not the height itself, so that larger text still fits.
            foreach (var card in (FrameworkElement[])[Card, RecentPanel, AddedPanel, MostPlayedPanel, HighestRatedPanel, RandomPanel])
            {
                card.MinHeight = height;
            }
            foreach (var panel in (AlbumPanel[])[RecentPanel, AddedPanel, MostPlayedPanel, HighestRatedPanel])
            {
                panel.MaxTiles = rows;
            }
            FitRandomAlbums();
        }

        private void RandomPanel_AreaSizeChanged(object? sender, EventArgs e) => FitRandomAlbums();

        /// <summary>Shows whole rows of random albums, with as many columns as fill the card best.</summary>
        private void FitRandomAlbums()
        {
            const double spacing = 8;
            double width = RandomPanel.AreaWidth;
            if (arrangement != Arrangement.Wide || width <= 0)
            {
                RandomPanel.Columns = arrangement == Arrangement.TwoColumns ? 8 : 4;
                RandomPanel.MaxTiles = 16;
                return;
            }
            double height = AlbumPanel.GetAreaHeight(RandomPanel.MinHeight);
            var (columns, rows, _) = Enumerable.Range(3, 3).Select(columns =>
            {
                double tile = (width - (columns - 1) * spacing) / columns + spacing;
                int rows = Math.Max(1, (int)((height + spacing) / tile));
                return (columns, rows, Unused: Math.Abs(height + spacing - rows * tile));
            }).MinBy(fit => fit.Unused);
            RandomPanel.Columns = columns;
            RandomPanel.MaxTiles = columns * rows;
        }

        private async void SongMixButton_Click(object sender, RoutedEventArgs e) =>
            await PlayMix(SongMixButton, () => Mixes.GetSongMix(servers.ActiveServers));

        private async void AlbumMixButton_Click(object sender, RoutedEventArgs e) =>
            await PlayMix(AlbumMixButton, () => Mixes.GetAlbumMix(servers.ActiveServers));

        /// <summary>Loads a mix and replaces the queue with it, unless the user starts something else meanwhile.</summary>
        private async Task PlayMix(Button button, Func<Task<List<Song>>> load)
        {
            Button[] buttons = [SongMixButton, AlbumMixButton, DecadeMixButton];
            string name = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(button);
            object icon = button.Content;
            int starts = player.MusicStarts;
            button.Content = new ProgressRing { IsActive = true, Width = 16, Height = 16 };
            SetEnabled(false);
            try
            {
                var songs = await load();
                if (starts != player.MusicStarts)
                {
                    return;
                }
                if (songs.Count == 0)
                {
                    App.Current.Window?.ShowNotice("No songs were found.", name);
                    return;
                }
                player.PlayNow(songs);
            }
            catch (Exception ex)
            {
                App.Current.Window?.ShowNotice(App.DescribeError(ex), name);
            }
            finally
            {
                button.Content = icon;
                SetEnabled(true);
            }

            void SetEnabled(bool enabled)
            {
                foreach (var b in buttons)
                {
                    b.IsEnabled = enabled;
                }
            }
        }

        /// <summary>Finds out which decades have music, unless that is known or on its way.</summary>
        private async void FindDecades()
        {
            if (decades is { IsFaulted: false, IsCanceled: false })
            {
                return;
            }
            var search = decades = Mixes.FindDecades(servers.ActiveServers);
            ShowDecades();
            try
            {
                await search;
            }
            catch (Exception)
            {
                // Tried again when the menu opens.
            }
            if (search == decades)
            {
                ShowDecades();
            }
        }

        private void DecadeMenu_Opening(object? sender, object e) => FindDecades();

        private void ShowDecades()
        {
            DecadeMenu.Items.Clear();
            if (decades is { IsCompletedSuccessfully: true, Result.Count: > 0 })
            {
                foreach (var decade in decades.Result)
                {
                    var item = new MenuFlyoutItem { Text = decade.Name };
                    item.Click += async (_, _) => await PlayMix(DecadeMixButton, () => Mixes.GetDecadeMix(decade));
                    DecadeMenu.Items.Add(item);
                }
                return;
            }
            DecadeMenu.Items.Add(new MenuFlyoutItem
            {
                Text = decades switch
                {
                    { IsCompletedSuccessfully: true } => "No songs with a year",
                    { IsCompleted: true } => "The server could not be reached",
                    _ => "Finding decades…",
                },
                IsEnabled = false,
            });
        }
    }
}
