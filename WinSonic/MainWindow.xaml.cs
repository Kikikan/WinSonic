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

        private static readonly List<Type> BackAllowedPages = [typeof(AlbumDetailPage), typeof(ArtistDetailPage), typeof(PlaylistDetailPage), typeof(GenreDetailPage), typeof(PlayerPage)];
        public Frame NavFrame { get { return ContentFrame; } }
        private bool _isLoading = true;
        public bool IsLoading { get => _isLoading; set { _isLoading = value; LoadingOverlay.Visibility = value ? Visibility.Visible : Visibility.Collapsed; } }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            DispatcherQueue.TryEnqueue(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)));

        public NowPlayingInfo? NowPlaying { get; private set; }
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
                CoverImage.Source = NowPlaying?.Cover is Uri uri ? new BitmapImage(uri) : null;
            }
            OnPropertyChanged(nameof(NowPlaying));
        }

        private async void Grid_Loaded(object sender, RoutedEventArgs e)
        {
            await UnsuccessfulConnectionDialog.ShowDialog(MainGrid.XamlRoot, await ((App)Application.Current).RoamingSettings.ServerSettings.InitializeServers());
            IsLoading = false;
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
                ContentFrame.Navigate(navPageType, null, transitionInfo);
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
                ContentFrame.GoBack();
            }
            return true;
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

        private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
        {
            if (e.SourcePageType != typeof(PlayerPage))
            {
                SongInfoStackPanel.Visibility = Visibility.Visible;
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    var animation = ConnectedAnimationService.GetForCurrentView().GetAnimation("coverImageBackAnimation");

                    if (animation != null)
                    {
                        animation.Configuration = new DirectConnectedAnimationConfiguration();
                        animation.TryStart(CoverImage);
                    }
                });
            }
            UpdateBackButton();
        }

        private void SongInfoButton_Click(object sender, RoutedEventArgs e)
        {
            var animationService = ConnectedAnimationService.GetForCurrentView();
            animationService.PrepareToAnimate("coverImageAnimation", CoverImage);
            NavFrame.Navigate(typeof(PlayerPage));
            SongInfoStackPanel.Visibility = Visibility.Collapsed;
        }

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
                        ContentFrame.Navigate(typeof(SongsPage), suggestion.Object.Id, new EntranceNavigationTransitionInfo());
                        MainNav.SelectedItem = MainNav.MenuItems.Select(obj => (NavigationViewItem)obj)
                            .Where(item => (string)item.Tag == typeof(SongsPage).ToString())
                            .First();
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
                    if (ContentFrame.CurrentSourcePageType != typeof(AlbumsPage))
                    {
                        ContentFrame.Navigate(typeof(AlbumsPage));
                        ContentFrame.Navigate(typeof(AlbumsPage), suggestion.Object.Id, new EntranceNavigationTransitionInfo());
                        MainNav.SelectedItem = MainNav.MenuItems.Select(obj => (NavigationViewItem)obj)
                            .Where(item => (string)item.Tag == typeof(AlbumsPage).ToString())
                            .First();
                    }
                    ContentFrame.Navigate(typeof(AlbumDetailPage), album);
                }
                else if (suggestion.Object is DetailedArtist artist)
                {
                    if (ContentFrame.CurrentSourcePageType != typeof(ArtistsPage))
                    {
                        ContentFrame.Navigate(typeof(ArtistsPage));
                        ContentFrame.Navigate(typeof(ArtistsPage), suggestion.Object.Id, new EntranceNavigationTransitionInfo());
                        MainNav.SelectedItem = MainNav.MenuItems.Select(obj => (NavigationViewItem)obj)
                            .Where(item => (string)item.Tag == typeof(ArtistsPage).ToString())
                            .First();
                    }
                    ContentFrame.Navigate(typeof(ArtistDetailPage), artist);
                }
                else if (suggestion.Object is DetailedPlaylist playlist)
                {
                    if (ContentFrame.CurrentSourcePageType != typeof(PlaylistPage))
                    {
                        ContentFrame.Navigate(typeof(PlaylistPage));
                        ContentFrame.Navigate(typeof(PlaylistPage), suggestion.Object.Id, new EntranceNavigationTransitionInfo());
                        MainNav.SelectedItem = MainNav.MenuItems.Select(obj => (NavigationViewItem)obj)
                            .Where(item => (string)item.Tag == typeof(PlaylistPage).ToString())
                            .First();
                    }
                    ContentFrame.Navigate(typeof(PlaylistDetailPage), playlist);
                }
            }
        }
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
