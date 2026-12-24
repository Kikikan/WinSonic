using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using WinSonic.Player;

namespace WinSonic.Controls
{
    /// <summary>
    /// The player as a card on the home page, where there is no player bar: everything the bar has, and the place in
    /// the queue. Leaving the page turns it into the bar; see <see cref="PlayerFlight"/>.
    /// </summary>
    public sealed partial class PlayerCard : UserControl
    {
        private readonly PlayerService player = App.Current.Player;
        private bool isBeside = true;

        public PlayerCard()
        {
            InitializeComponent();
        }

        /// <summary>The parts that turn into the bar's.</summary>
        internal PlayerParts Parts => new(Outline, Outline.CornerRadius.TopLeft, CoverBox, InfoText, Controls, [HeadingText, PlaceText, EmptyText]);

        /// <summary>The song, which moves to and from the player page.</summary>
        internal AlbumParts Song => new(MainWindow.SongKey, CoverImage.Source != null ? CoverBox : null, CoverBox.CornerRadius.TopLeft,
            CoverImage.Source, InfoText, TitleText, SubtitleText, [CoverBox]);

        /// <summary>
        /// Fits the card beside other panels, or, if not <paramref name="beside"/>, above them, where it is lower to
        /// leave them room.
        /// </summary>
        public void SetLayout(bool beside, bool narrow)
        {
            isBeside = beside;
            FitCover();
            HeadingText.Margin = new Thickness(0, beside ? 6 : 0, 0, beside ? 6 : 0); // As high as the other cards' titles.
            Controls.Stacked = beside || narrow;
            Body.RowSpacing = beside ? 10 : 4;
        }

        private void Body_SizeChanged(object sender, SizeChangedEventArgs e) => FitCover();

        /// <summary>A higher card has a larger cover, as long as that leaves the song's name room.</summary>
        private void FitCover()
        {
            double size = 64;
            if (isBeside)
            {
                double free = Body.ActualHeight - HeadingText.ActualHeight - HeadingText.Margin.Top - HeadingText.Margin.Bottom
                    - Controls.ActualHeight - 2 * Body.RowSpacing;
                size = Math.Clamp(free, 104, Math.Max(104, Body.ActualWidth - 14 - 140));
            }
            CoverBox.Width = CoverBox.Height = size;
        }

        private void PlayerCard_Loaded(object sender, RoutedEventArgs e)
        {
            // Unsubscribe first: Loaded can come twice without Unloaded in between.
            Unsubscribe();
            player.NowPlayingChanged += Player_Changed;
            player.QueueChanged += Player_Changed;
            player.IsPlayingChanged += Player_Changed;
            App.Current.QueueKeeper.Loaded += Player_Changed;
            Update();
        }

        private void PlayerCard_Unloaded(object sender, RoutedEventArgs e) => Unsubscribe();

        private void Unsubscribe()
        {
            player.NowPlayingChanged -= Player_Changed;
            player.QueueChanged -= Player_Changed;
            player.IsPlayingChanged -= Player_Changed;
            App.Current.QueueKeeper.Loaded -= Player_Changed;
        }

        private void Player_Changed(object? sender, EventArgs e) => Update();

        public void Update()
        {
            int count = player.Queue.Count;
            bool radio = player.CurrentStation != null;
            bool hasContent = count > 0 || radio;
            bool loading = !hasContent && !App.Current.QueueKeeper.IsLoaded;
            var info = player.NowPlaying;
            int index = player.CurrentIndex;

            HeadingText.Text = !hasContent ? "Player" : radio ? "Radio" : player.IsPlaying ? "Now playing" : "Continue listening";
            TitleText.Text = info?.Title ?? "";
            SubtitleText.Text = info?.Subtitle ?? "";
            PlaceText.Text = radio ? "Live" : index >= 0 ? $"Song {index + 1:N0} of {count:N0}" : "";
            CoverImage.Source = MainWindow.Instance?.Cover;
            // Not disabled, which would give it a background.
            SongInfoButton.IsHitTestVisible = SongInfoButton.IsTabStop = hasContent;
            InfoText.Visibility = PlaceText.Visibility = hasContent ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Visibility = hasContent ? Visibility.Collapsed : Visibility.Visible;

            // Invisible instead of collapsed, so that the card has its size from the start.
            Body.Opacity = loading ? 0 : 1;
            Body.IsHitTestVisible = !loading;
            LoadingRing.IsActive = loading;
            LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SongInfoButton_Click(object sender, RoutedEventArgs e) => MainWindow.Instance?.OpenPlayerPage();
    }
}
