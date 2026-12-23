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
    /// The first page: the player as a card, the start of some album lists, and random mixes. The window's player bar is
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
            foreach (var panel in (AlbumPanel[])[AddedPanel, MostPlayedPanel, RecentPanel, RandomPanel])
            {
                panel.AlbumClick += (_, album) =>
                {
                    openedPanel = panel;
                    App.Current.Window?.OpenAlbum(album);
                };
            }
            ShowDecades();
            servers.ServerChanged += async (_, _) => await Refresh();
        }

        internal PlayerCard Player => Card;

        /// <summary>The parts of a list's albums that move to and from its own page.</summary>
        internal AlbumsView? GetAlbums(SubsonicApiHelper.AlbumListType list)
        {
            AlbumPanel[] panels = [AddedPanel, MostPlayedPanel, RecentPanel];
            return GetAlbums(panels.FirstOrDefault(p => p.List == list));
        }

        /// <summary>The parts of the albums among which the last one was opened.</summary>
        internal AlbumsView? GetOpenedAlbums() => GetAlbums(openedPanel);

        private AlbumsView? GetAlbums(AlbumPanel? panel) =>
            panel == null ? null : new(panel.Parent == ListsPanel ? Scroller : this, panel.GetParts(), []);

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
                await Task.WhenAll(MostPlayedPanel.Load(), RecentPanel.Load());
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
            await Task.WhenAll(AddedPanel.Load(), MostPlayedPanel.Load(), RecentPanel.Load(), RandomPanel.Load());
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
                >= 780 => Arrangement.Wide,
                >= 520 => Arrangement.TwoColumns,
                _ => Arrangement.OneColumn,
            });
            // The first row doesn't scroll, so in a wide but low window its covers must not push out the lists. What is
            // taken off is the page's title, the panel's own, and the texts below both rows of covers.
            AddedPanel.MaxTileWidth = arrangement == Arrangement.Wide
                ? Math.Clamp(((e.NewSize.Height - 60) * 0.55 - 74) / 2 - 44, 72, 160)
                : 160;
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
            CardColumn.Width = wide ? new GridLength(330) : new GridLength(1, GridUnitType.Star);
            AddedColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            FixedPanel.ColumnSpacing = wide ? 14 : 0;

            // Beside the card there, and scrolling with the lists otherwise.
            Panel parent = wide ? FixedPanel : ListsPanel;
            if (AddedPanel.Parent != parent)
            {
                ((Panel)AddedPanel.Parent).Children.Remove(AddedPanel);
                parent.Children.Insert(wide ? 1 : 0, AddedPanel); // The Tab key follows this order.
            }

            int columns = wide ? 3 : value == Arrangement.TwoColumns ? 2 : 1;
            ListsPanel.ColumnDefinitions.Clear();
            for (int i = 0; i < columns; i++)
            {
                ListsPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            switch (value)
            {
                case Arrangement.Wide:
                    Place(AddedPanel, 0, 1);
                    Place(MostPlayedPanel, 0, 0);
                    Place(RecentPanel, 0, 1);
                    Place(RandomPanel, 0, 2);
                    break;
                case Arrangement.TwoColumns:
                    Place(AddedPanel, 0, 0, span: 2);
                    Place(MostPlayedPanel, 1, 0);
                    Place(RecentPanel, 1, 1);
                    Place(RandomPanel, 2, 0, span: 2);
                    break;
                default:
                    Place(AddedPanel, 0, 0);
                    Place(MostPlayedPanel, 1, 0);
                    Place(RecentPanel, 2, 0);
                    Place(RandomPanel, 3, 0);
                    break;
            }
            FitRandomAlbums();

            static void Place(FrameworkElement panel, int row, int column, int span = 1)
            {
                Grid.SetRow(panel, row);
                Grid.SetColumn(panel, column);
                Grid.SetColumnSpan(panel, span);
            }
        }

        private void Panel_AreaSizeChanged(object? sender, EventArgs e) => FitRandomAlbums();

        /// <summary>Beside the lists, shows as many whole rows of random albums as fit without making the panels higher.</summary>
        private void FitRandomAlbums()
        {
            const int columns = 4;
            const double spacing = 8;
            double cover = (RandomPanel.AreaSize.Width - (columns - 1) * spacing) / columns;
            if (arrangement != Arrangement.Wide || cover <= 0)
            {
                RandomPanel.MaxTiles = RandomPanel.Count;
                return;
            }
            double height = Math.Max(MostPlayedPanel.AreaSize.Height, RecentPanel.AreaSize.Height);
            RandomPanel.MaxTiles = columns * Math.Max(1, (int)((height + spacing) / (cover + spacing)));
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
