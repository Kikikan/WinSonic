using FuzzySharp;
using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using WinRT.Interop;
using WinSonic.Controls;
using WinSonic.Model.Api;
using WinSonic.Pages;
using WinSonic.Pages.Details;
using WinSonic.Player;
using WinSonic.ViewModel;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic
{
    /// <summary>
    /// An empty window that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MainWindow : Window, INotifyPropertyChanged
    {
        public static MainWindow? Instance { get; private set; } // Singleton for easy access

        private static readonly List<Type> BackAllowedPages = [typeof(AlbumDetailPage), typeof(ArtistDetailPage), typeof(PlaylistDetailPage), typeof(GenreDetailPage), typeof(PlayerPage), typeof(AlbumListPage)];
        public Frame NavFrame { get { return ContentFrame; } }
        private bool _isLoading = true;
        public bool IsLoading { get => _isLoading; set { _isLoading = value; LoadingOverlay.Visibility = value ? Visibility.Visible : Visibility.Collapsed; } }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            DispatcherQueue.TryEnqueue(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)));

        public NowPlayingInfo? NowPlaying { get; private set; }
        /// <summary>
        /// The playing song's cover. The bar and the home page's card share this one image: a second one would only load
        /// once it is visible, and the cover would be empty for a moment when one player turns into the other.
        /// </summary>
        internal BitmapImage? Cover { get; private set; }
        public ICommand ShowWindowCommand { get; }
        public ICommand DoubleClickCommand { get; }
        public ICommand? CancelCloseCommand { get; }
        public ICommand ExitApplicationCommand { get; }
        public ICommand ShowMiniPlayerCommand => new RelayCommand(ShowMiniPlayerFlyout);
        private MiniPlayerWindow? _miniPlayerWindow;


        internal ImmutableList<Suggestion> Suggestions { get; private set; } = [];
        internal event EventHandler SuggestionsChanged;

        public MainWindow()
        {
            Instance = this;
            InitializeComponent();
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            this.Closed += OnWindowClosing;

            ShowWindowCommand = new RelayCommand(ShowWindow);
            ExitApplicationCommand = new RelayCommand(ExitApplication);
            DoubleClickCommand = new RelayCommand(DoubleClick);

            App.Current.Player.NowPlayingChanged += Player_NowPlayingChanged;
            App.Current.Player.QueueChanged += (_, _) => UpdatePlayerBar();
            App.Current.Player.RadioFailed += (_, message) => ShowNotice(message, "Radio");
            noticeTimer.Tick += (_, _) => { noticeTimer.Stop(); NoticeInfoBar.IsOpen = false; };
            // Preview: the shortcuts work wherever the focus is, even in a list that would use the key itself.
            MainGrid.PreviewKeyDown += MainGrid_PreviewKeyDown;
            // Handled ones too: controls under the pointer handle the mouse's back button like any other press.
            MainGrid.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(MainGrid_PointerPressed), true);
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 900));
        }

        private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(8) };

        /// <summary>Shows a problem without blocking the window, e.g. "Could not reach the server". It closes by itself.</summary>
        public void ShowNotice(string message, string title = "Connection problem", InfoBarSeverity severity = InfoBarSeverity.Warning)
        {
            NoticeInfoBar.Severity = severity;
            NoticeInfoBar.Title = title;
            NoticeInfoBar.Message = message;
            NoticeInfoBar.IsOpen = true;
            noticeTimer.Stop();
            noticeTimer.Start();
        }

        public void OpenSettings()
        {
            MainNav.SelectedItem = MainNav.SettingsItem;
            NavView_Navigate(MainNav, typeof(SettingsPage), new EntranceNavigationTransitionInfo());
        }

        /// <summary>
        /// Space: play/pause. Ctrl+Left/Right: previous/next song. Ctrl+F: search. Ctrl+L: favourite the playing song.
        /// Keys that text boxes and buttons use themselves are left to them.
        /// </summary>
        private async void MainGrid_PreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            var player = App.Current.Player;
            bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var focused = Content.XamlRoot is XamlRoot root ? Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) : null;
            bool typing = focused is TextBox or PasswordBox or RichEditBox or AutoSuggestBox;
            switch (e.Key)
            {
                case Windows.System.VirtualKey.Space when !ctrl && !typing
                    && focused is not (Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or ToggleSwitch or ComboBox or MenuFlyoutItem):
                    player.TogglePlayPause();
                    break;
                case Windows.System.VirtualKey.Right when ctrl && !typing:
                    player.Next();
                    break;
                case Windows.System.VirtualKey.Left when ctrl && !typing:
                    player.Previous();
                    break;
                case Windows.System.VirtualKey.F when ctrl:
                    FocusSearch();
                    break;
                case Windows.System.VirtualKey.L when ctrl && player.CurrentSong is Song song:
                    e.Handled = true;
                    await ViewModels.Favourites.Toggle(song);
                    return;
                default:
                    return;
            }
            e.Handled = true;
        }

        private void FocusSearch()
        {
            if (!MainNav.IsPaneOpen)
            {
                // A closed pane only has a button in the box's place. The box can be focused once it is laid out.
                MainNav.IsPaneOpen = true;
                MainNav.UpdateLayout();
            }
            SearchBox.Focus(FocusState.Keyboard);
        }

        private void Player_NowPlayingChanged(object? sender, EventArgs e)
        {
            var cover = NowPlaying?.Cover;
            NowPlaying = App.Current.Player.NowPlaying;
            // Only when it changes: a new track on a station keeps the picture.
            if (NowPlaying?.Cover != cover)
            {
                Cover = NowPlaying?.Cover is Uri uri ? new BitmapImage(uri) : null;
                CoverImage.Source = Cover;
            }
            OnPropertyChanged(nameof(NowPlaying));
            UpdatePlayerBar();
        }

        private void PlayerBarHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // Leaves the seek bar its room, however long the title is.
            SongInfoText.MaxWidth = Math.Clamp(e.NewSize.Width * 0.25, 100, 360);
        }

        /// <summary>There is something to play, whether it plays or not.</summary>
        private static bool HasContent => App.Current.Player.Queue.Count > 0 || App.Current.Player.CurrentStation != null;

        private bool ShowsPlayerBar => PlayerBarHost.Visibility == Visibility.Visible && !barIsLeaving;
        // The bar is sliding away and will be collapsed.
        private bool barIsLeaving;

        /// <summary>
        /// Shows the player bar if there is something to play and the page has no player of its own. This is the only place
        /// that decides it.
        /// </summary>
        /// <param name="slide">Whether the bar comes and goes with an animation, if it does.</param>
        private void UpdatePlayerBar(bool slide = true)
        {
            bool show = HasContent && ContentFrame.Content is not (null or HomePage);
            if (show == ShowsPlayerBar)
            {
                return;
            }
            if (show)
            {
                if (barIsLeaving)
                {
                    Flight.Stop();
                }
                PlayerBarHost.Visibility = Visibility.Visible;
                if (slide)
                {
                    MainGrid.UpdateLayout();
                    Flight.SlideIn(PlayerBarHost);
                }
            }
            else if (slide)
            {
                barIsLeaving = true;
                Flight.SlideOut(PlayerBarHost, Collapse);
            }
            else
            {
                Collapse();
            }

            void Collapse()
            {
                barIsLeaving = false;
                PlayerBarHost.Visibility = Visibility.Collapsed;
            }
        }

        private PlayerParts BarParts()
        {
            // The player page shows the cover and the title itself.
            bool hasInfo = SongInfoStackPanel.Visibility == Visibility.Visible;
            return new(PlayerBarHost, 0, hasInfo ? CoverBox : null, hasInfo ? SongInfoText : null, PlayerControls, []);
        }

        private async void Grid_Loaded(object sender, RoutedEventArgs e)
        {
            await UnsuccessfulConnectionDialog.ShowDialog(MainGrid.XamlRoot, await ((App)Application.Current).RoamingSettings.ServerSettings.InitializeServers());
            IsLoading = false;
            if (ContentFrame.Content == null)
            {
                MainNav.SelectedItem = HomeItem;
                ContentFrame.Navigate(typeof(HomePage), null, new SuppressNavigationTransitionInfo());
            }
            App.Current.Songs.ResumeDownloads();
            await App.Current.QueueKeeper.Start();
        }

        private void ContentFrame_NavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            e.Handled = true;
            ((App)Application.Current).ShowError($"Could not open {e.SourcePageType.Name}", e.Exception);
        }

        private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            if (args.IsSettingsInvoked == true)
            {
                NavView_Navigate(sender, typeof(SettingsPage), args.RecommendedNavigationTransitionInfo);
            }
            else if (args.InvokedItemContainer != null && args.InvokedItemContainer.Tag != null)
            {
                string? tagString = args.InvokedItemContainer.Tag.ToString();
                if (tagString != null)
                {
                    Type? navPageType = Type.GetType(tagString);
                    if (navPageType != null)
                    {
                        NavView_Navigate(sender, navPageType, args.RecommendedNavigationTransitionInfo);
                    }
                }
            }
        }

        private void NavView_Navigate(NavigationView sender, Type navPageType, NavigationTransitionInfo transitionInfo)
        {
            Type preNavPageType = ContentFrame.CurrentSourcePageType;

            if (navPageType is not null && !Type.Equals(preNavPageType, navPageType))
            {
                OpenPage(navPageType, null, transitionInfo);
            }
        }

        /// <param name="transition">Not used to and from the home page: the player moves then, so the page has to stand still.
        /// Windows' transitions would also keep the home page for a moment, and its card beside the player that leaves it.</param>
        private void OpenPage(Type page, object? parameter, NavigationTransitionInfo transition)
        {
            bool leavesHome = ContentFrame.Content is HomePage;
            if (leavesHome || page == typeof(HomePage))
            {
                transition = new SuppressNavigationTransitionInfo();
            }
            Navigate(page, () => ContentFrame.Navigate(page, parameter, transition));
            if (leavesHome && ContentFrame.Content is not HomePage)
            {
                FadeInPage();
            }
        }

        private void FadeInPage()
        {
            if (ContentFrame.Content is Page { Content: UIElement content })
            {
                Motion.Enter(content);
            }
        }

        private void MainNav_BackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args) => TryGoBack();

        private void BackAccelerator_Invoked(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender, Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args)
        {
            args.Handled = TryGoBack();
        }

        private void MainGrid_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (e.GetCurrentPoint(MainGrid).Properties.IsXButton1Pressed)
            {
                e.Handled = TryGoBack();
            }
        }

        private bool CanGoBack => ContentFrame.Content is SettingsPage settings
            ? settings.CanGoBack
            : ContentFrame.CanGoBack && BackAllowedPages.Contains(ContentFrame.CurrentSourcePageType);

        private bool TryGoBack()
        {
            if (IsLoading || !CanGoBack)
            {
                return false;
            }
            if (ContentFrame.Content is SettingsPage settings)
            {
                settings.GoBack();
            }
            else
            {
                var page = ContentFrame.BackStack[^1].SourcePageType;
                if (page == typeof(HomePage))
                {
                    // As in OpenPage.
                    Navigate(page, () => ContentFrame.GoBack(new SuppressNavigationTransitionInfo()));
                }
                else if (IsOpenedFrom(page))
                {
                    MoveAlbums(null, page, () => ContentFrame.GoBack(new SuppressNavigationTransitionInfo()));
                }
                else
                {
                    Navigate(page, ContentFrame.GoBack);
                }
            }
            return true;
        }

        /// <summary>Whether what the open page is about is shown on the given page, and moves back there.</summary>
        private bool IsOpenedFrom(Type page) => ContentFrame.Content switch
        {
            AlbumDetailPage => page == typeof(AlbumListPage) || page == typeof(AlbumsPage) || page == typeof(ArtistDetailPage) || page == typeof(GenreDetailPage),
            ArtistDetailPage => page == typeof(ArtistsPage),
            GenreDetailPage => page == typeof(GenrePage),
            PlaylistDetailPage => page == typeof(PlaylistPage),
            _ => false,
        };

        internal void OpenAlbumList(AlbumListRequest request) => MoveAlbums(request.List, typeof(AlbumListPage),
            () => ContentFrame.Navigate(typeof(AlbumListPage), request, new SuppressNavigationTransitionInfo()));

        /// <summary>Opens the page of an album, artist, genre or playlist that the open page shows.</summary>
        internal void OpenItem(Type page, object item) =>
            MoveAlbums(null, page, () => ContentFrame.Navigate(page, item, new SuppressNavigationTransitionInfo()));

        /// <summary>Changes the page, and moves the albums back if that leads from a full list or an album to the home page, or
        /// the song if it leads from the player page.</summary>
        private void Navigate(Type page, Action navigate)
        {
            if (ContentFrame.Content is PlayerPage)
            {
                MoveSong(navigate);
            }
            else if (page == typeof(HomePage) && ContentFrame.Content is AlbumListPage list)
            {
                MoveAlbums(list.List, page, navigate);
            }
            else if (page == typeof(HomePage) && ContentFrame.Content is AlbumDetailPage)
            {
                MoveAlbums(null, page, navigate);
            }
            else
            {
                navigate();
            }
        }

        /// <summary>Changes between two pages, and moves the albums (or artists, genres, playlists) that both show. The
        /// others of a full list come up from below when it is opened, and go back there when it is left for the home page.</summary>
        /// <param name="list">The list that is opened or left, or null if it is something else.</param>
        /// <param name="target">The page that <paramref name="navigate"/> opens.</param>
        private void MoveAlbums(SubsonicApiHelper.AlbumListType? list, Type target, Action navigate)
        {
            var from = Albums.Measure(GetAlbums(target));
            object left = ContentFrame.Content;
            var others = list == null ? OtherAlbums.Ignore : left is AlbumListPage ? OtherAlbums.Leave : OtherAlbums.Enter;
            navigate();
            object opened = ContentFrame.Content;
            if (ReferenceEquals(left, opened))
            {
                return;
            }
            if (from == null)
            {
                FadeInPage(); // Nothing moves, for example because the album was opened from the search.
                return;
            }
            MainGrid.UpdateLayout();
            if (!Albums.Start(from, GetAlbums(left.GetType()), others))
            {
                // The page may need another moment to create its albums.
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (ReferenceEquals(ContentFrame.Content, opened))
                    {
                        MainGrid.UpdateLayout();
                        if (!Albums.Start(from, GetAlbums(left.GetType()), others))
                        {
                            FadeInPage(); // An image may not be loaded.
                        }
                    }
                });
            }

            AlbumsView? GetAlbums(Type other) => ContentFrame.Content switch
            {
                HomePage home => list is SubsonicApiHelper.AlbumListType type ? home.GetAlbums(type) : home.GetOpenedAlbums(),
                IFlightPage page => page.GetView(other),
                _ => null,
            };
        }

        /// <summary>The playing song is the same thing wherever it is shown, even if the next one starts meanwhile.</summary>
        internal static readonly object SongKey = new();

        /// <summary>Changes to or from the player page, and moves the cover and the title of the song.</summary>
        private void MoveSong(Action navigate)
        {
            var from = SongMove.Measure(GetSong());
            object left = ContentFrame.Content;
            navigate();
            if (from != null && !ReferenceEquals(left, ContentFrame.Content))
            {
                (ContentFrame.Content as HomePage)?.Player.Update(); // It doesn't follow the player while another page is open.
                MainGrid.UpdateLayout();
                SongMove.Start(from, GetSong(), OtherAlbums.Ignore);
            }

            // The song crosses the whole window, so that is what cuts it off.
            AlbumsView? GetSong() => !HasContent ? null : ContentFrame.Content switch
            {
                PlayerPage page => new(MainGrid, [page.Song], page.Rest),
                HomePage home => new(MainGrid, [home.Player.Song], []),
                _ when ShowsPlayerBar => new(MainGrid, [new(SongKey, Cover != null ? CoverBox : null, CoverBox.CornerRadius.TopLeft, Cover,
                    SongInfoText, SongTitleText, SongSubtitleText, [CoverBox])], []),
                _ => null,
            };
        }

        /// <summary>Lets albums that a full list got from the server come up from below, like those it had when it was opened.</summary>
        internal void EnterAlbums(AlbumListPage page, IReadOnlySet<InfoWithPicture> added)
        {
            if (ReferenceEquals(ContentFrame.Content, page))
            {
                MainGrid.UpdateLayout();
                var albums = added.Select(a => (object)a.ApiObject).ToHashSet();
                Albums.Enter(page.GetView(), album => albums.Contains(album.Album));
            }
        }

        /// <summary>The settings have pages of their own to go back from, and call this when theirs changes.</summary>
        internal void UpdateBackButton() => MainNav.IsBackEnabled = CanGoBack;

        public void ShowFromTray()
        {
            this.Show();         // Show window if hidden
            this.Activate();     // Bring to foreground and give focus
                                 // Try to bring window to foreground
            var hwnd = WindowNative.GetWindowHandle(this);

            SetForegroundWindow(hwnd);
            SetFocus(hwnd);
        }

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern IntPtr SetFocus(IntPtr hWnd);


        private void OnWindowClosing(object sender, WindowEventArgs args)
        {
            args.Handled = true;
            this.Hide();
        }
        private void ShowWindow()
        {
            // Close mini player if open
            DispatcherQueue.TryEnqueue(() => _miniPlayerWindow?.Close());
            DispatcherQueue.TryEnqueue(() => _miniPlayerWindow = null);
            this.ShowFromTray();
        }

        private void DoubleClick()
        {
            _doubleClicked = true;

            // Cancel any pending single-click show
            _clickTimer?.Dispose();
            _clickTimer = null;

            DispatcherQueue.TryEnqueue(() =>
            {
                ShowWindow();
            });
        }

        private System.Threading.Timer? _clickTimer;
        private readonly int DoubleClickDelay = 300; // milliseconds

        private bool _doubleClicked = false;
        private void ShowMiniPlayerFlyout()
        {
            _doubleClicked = false;

            _clickTimer = new System.Threading.Timer(_ =>
            {
                if (!_doubleClicked)
                {
                    // Show mini player on UI thread
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (_miniPlayerWindow == null)
                        {
                            _miniPlayerWindow = new MiniPlayerWindow();
                            _miniPlayerWindow.Closed += (s, e) => _miniPlayerWindow = null;
                            _miniPlayerWindow.Activate();
                        }
                        else
                        {
                            _miniPlayerWindow.Activate();
                        }
                    });
                }
                _clickTimer?.Dispose();
                _clickTimer = null;
            }, null, DoubleClickDelay, System.Threading.Timeout.Infinite);

        }

        private void ExitApplication()
        {
            TrayIcon.Dispose();
            DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    await App.Current.QueueKeeper.Stop();
                    await App.Current.Songs.Flush();
                }
                finally
                {
                    Environment.Exit(0);
                }
            });
        }

        // The page that was open before the last navigation.
        private Type? leftPage;

        private void ContentFrame_Navigating(object sender, NavigatingCancelEventArgs e)
        {
            Albums.Stop();
            SongMove.Stop();
            leftPage = ContentFrame.CurrentSourcePageType;
            var home = ContentFrame.Content as HomePage;
            bool changesPlayer = HasContent && home != null != (e.SourcePageType == typeof(HomePage));
            Flight.Prepare(!changesPlayer ? null : home != null ? home.Player.Parts : ShowsPlayerBar ? BarParts() : null);
        }

        /// <summary>Turns the player that was visible before the page changed into the one that is now.</summary>
        /// <param name="page">The page that was opened.</param>
        private void MovePlayer(Page page, bool songArrives)
        {
            // Not at once: a layout before the page's OnNavigatedTo, which comes after Navigated, would evaluate its
            // bindings without what it was opened with. Loaded still comes before the page is first drawn.
            page.Loaded += Page_Loaded;

            void Page_Loaded(object sender, RoutedEventArgs e)
            {
                page.Loaded -= Page_Loaded;
                if (!ReferenceEquals(ContentFrame.Content, page))
                {
                    return;
                }
                var home = page as HomePage;
                home?.Player.Update(); // It doesn't follow the player while another page is open.
                MainGrid.UpdateLayout();
                if (home != null)
                {
                    Flight.Start(home.Player.Parts, Cover, NowPlaying, songArrives);
                }
                else
                {
                    Flight.Start(BarParts(), Cover, NowPlaying);
                }
            }
        }

        private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
        {
            // Before anything is animated: whatever happens to the animations, the right player is there.
            bool isPlayerPage = e.SourcePageType == typeof(PlayerPage);
            SongInfoStackPanel.Visibility = isPlayerPage ? Visibility.Collapsed : Visibility.Visible;
            UpdatePlayerBar(slide: false);
            if (Flight.IsPrepared && e.Content is Page page)
            {
                MovePlayer(page, songArrives: leftPage == typeof(PlayerPage));
            }
            UpdateBackButton();
        }

        private void SongInfoButton_Click(object sender, RoutedEventArgs e) => OpenPlayerPage();

        /// <summary>Opens the player page, where the cover and the title of the song move to.</summary>
        internal void OpenPlayerPage() => MoveSong(() => NavFrame.Navigate(typeof(PlayerPage), null, new SuppressNavigationTransitionInfo()));

        private async void AutoSuggestBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            string query = sender.Text;
            await Task.Delay(300);
            if (query != sender.Text) return;
            if (string.IsNullOrEmpty(query))
            {
                Suggestions = [];
                SuggestionsChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            List<Suggestion> suggestions = [];
            foreach (var server in ((App)Application.Current).RoamingSettings.ServerSettings.ActiveServers)
            {
                var result = await SubsonicApiHelper.Search(server, sender.Text);
                suggestions.AddRange(result.Item1.Select(obj => new Suggestion(obj, CalculateObjectScore(obj, query))));
                suggestions.AddRange(result.Item2.Select(obj => new Suggestion(obj, CalculateObjectScore(obj, query))));
                suggestions.AddRange(result.Item3.Select(obj => new Suggestion(obj, CalculateObjectScore(obj, query))));

                var playlists = await SubsonicApiHelper.GetPlaylists(server);
                suggestions.AddRange
                    (
                        playlists.Select(obj => new DetailedPlaylist(server, obj.Id, obj.Name, obj.Comment ?? "", obj.Owner ?? "", obj.Public ?? false, []))
                        .Select(playlist => new Suggestion(playlist, CalculateObjectScore(playlist, query)))
                    );
            }
            Suggestions = [.. suggestions.OrderByDescending(x => x.Score)];
            SuggestionsChanged?.Invoke(this, EventArgs.Empty);
            suggestions = [.. Suggestions.Where(x => x.Score > 0.25)];

            sender.ItemsSource = suggestions;
        }

        private double CalculateObjectScore(ApiObject obj, string query)
        {
            string searchText = query.ToLower();
            string? itemName = obj.ToString()?.ToLower();
            if (itemName == null)
            {
                return 0;
            }

            double nameSimilarity = Fuzz.Ratio(searchText, itemName) / 100.0;

            double exactMatchBonus = (itemName == searchText) ? 1.2 : 1.0;

            double startsWithBonus = itemName.StartsWith(searchText) ? 1.1 : 1.0;

            double typeWeight = obj switch
            {
                DetailedArtist => 1.3,
                Album => 1.2,
                Model.Api.Song => 1.1,
                _ => 1.0,
            };

            double score = nameSimilarity * 0.5 * exactMatchBonus * startsWithBonus * typeWeight;

            return score;
        }

        private async void AutoSuggestBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem is Suggestion suggestion)
            {
                if (MainNav.DisplayMode != NavigationViewDisplayMode.Expanded)
                {
                    MainNav.IsPaneOpen = false; // It is open over the page that is about to show.
                }
                if (suggestion.Object is Song song)
                {
                    if (ContentFrame.CurrentSourcePageType != typeof(SongsPage))
                    {
                        OpenPage(typeof(SongsPage), suggestion.Object.Id, new EntranceNavigationTransitionInfo());
                        SelectInMenu(typeof(SongsPage));
                    }
                    else
                    {
                        if (ContentFrame.Content is SongsPage page)
                        {
                            page.SelectSong(suggestion.Object.Id);
                        }
                    }
                }
                else if (suggestion.Object is Album album)
                {
                    OpenFound(typeof(AlbumDetailPage), typeof(AlbumsPage), album);
                }
                else if (suggestion.Object is DetailedArtist artist)
                {
                    OpenFound(typeof(ArtistDetailPage), typeof(ArtistsPage), artist);
                }
                else if (suggestion.Object is DetailedPlaylist playlist)
                {
                    OpenFound(typeof(PlaylistDetailPage), typeof(PlaylistPage), playlist);
                }
            }
        }

        /// <summary>Opens the page of something that was searched for. Going back from it leads to the full list.</summary>
        private void OpenFound(Type page, Type list, object found)
        {
            bool fromList = ContentFrame.CurrentSourcePageType == list;
            OpenPage(page, found, new EntranceNavigationTransitionInfo());
            if (!fromList && ContentFrame.CurrentSourcePageType == page)
            {
                // Not opened on the way: the player and the page move from what was visible.
                ContentFrame.BackStack.Add(new PageStackEntry(list, null, new EntranceNavigationTransitionInfo()));
                SelectInMenu(list);
            }
        }

        private void SelectInMenu(Type page) =>
            MainNav.SelectedItem = MainNav.MenuItems.Cast<NavigationViewItem>().First(item => (string)item.Tag == page.ToString());
    }
    // Simple RelayCommand implementation
    public class RelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool>? _canExecute;

        public RelayCommand(Action execute, Func<bool>? canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter)
        {
            return _canExecute?.Invoke() ?? true;
        }

        public void Execute(object? parameter)
        {
            _execute();
        }

        public void RaiseCanExecuteChanged()
        {
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
