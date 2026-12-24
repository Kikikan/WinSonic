using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using System.ComponentModel;
using WinSonic.Controls;
using WinSonic.Pages.Player;
using WinSonic.Player;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinSonic.Pages
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class PlayerPage : Page, INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            DispatcherQueue.TryEnqueue(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)));

        private NowPlayingInfo? NowPlaying;

        private int previousSelectedIndex = -1;

        public PlayerPage()
        {
            InitializeComponent();
            ShowNowPlaying();
            App.Current.Player.NowPlayingChanged += Player_NowPlayingChanged;
        }

        private void Player_NowPlayingChanged(object? sender, EventArgs e)
        {
            ShowNowPlaying();
            OnPropertyChanged(nameof(NowPlaying));
        }

        private void ShowNowPlaying()
        {
            var cover = NowPlaying?.Cover;
            NowPlaying = App.Current.Player.NowPlaying;
            Stars.Item = App.Current.Player.CurrentSong; // None on the radio.
            // Only when it changes: a new track on a station keeps the picture.
            if (NowPlaying?.Cover != cover)
            {
                Image.Source = MainWindow.Instance?.Cover; // Already loaded, so it can move here from the player bar.
            }
        }

        private void RightSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
        {
            SelectorBarItem selectedItem = sender.SelectedItem;
            int currentSelectedIndex = sender.Items.IndexOf(selectedItem);
            Type pageType = currentSelectedIndex switch
            {
                0 => typeof(QueuePage),
                1 => typeof(LyricsPage),
                _ => typeof(RelatedPage),
            };
            var slideNavigationTransitionEffect = currentSelectedIndex - previousSelectedIndex > 0 ? SlideNavigationTransitionEffect.FromRight : SlideNavigationTransitionEffect.FromLeft;

            // The first one comes with the page.
            ContentFrame.Navigate(pageType, null, previousSelectedIndex < 0 ? new SuppressNavigationTransitionInfo()
                : new SlideNavigationTransitionInfo() { Effect = slideNavigationTransitionEffect });

            previousSelectedIndex = currentSelectedIndex;

        }

        /// <summary>The song, which moves here from the player bar or the home page's card, and back.</summary>
        internal AlbumParts Song => new(MainWindow.SongKey, Image.Source != null ? Image : null, 0, Image.Source, SongText, SongTitleText,
            SongSubtitleText, [Image]);

        /// <summary>What fades in meanwhile.</summary>
        internal UIElement[] Rest => [HeaderText, AlbumText, Stars, RightPanel];

        private void Grid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            Image.MaxWidth = Math.Max(0, e.NewSize.Height - 140); // Leaves room for the texts and stars.
        }
    }
}
