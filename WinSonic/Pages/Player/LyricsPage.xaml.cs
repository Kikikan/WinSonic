using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Model.Api;
using WinSonic.Player;

namespace WinSonic.Pages.Player
{
    /// <summary>
    /// The lyrics of the playing song. Synced lyrics follow the song, and clicking a line plays from there.
    /// </summary>
    public sealed partial class LyricsPage : Page
    {
        /// <summary>How long the list stays where the user scrolled it before it follows the song again.</summary>
        private static readonly TimeSpan ScrollPause = TimeSpan.FromSeconds(4);

        private readonly PlayerService player = App.Current.Player;
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly List<LineView> lines = [];
        private Song? song;
        private SongLyrics? lyrics;
        private int scrolledTo = -1;
        private DateTime followAgainAt;

        public LyricsPage()
        {
            InitializeComponent();
            timer.Tick += (_, _) => Follow();
            // The list handles these itself, so ask for handled events too.
            LinesList.AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, _) => PauseFollowing()), true);
            LinesList.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => PauseFollowing()), true);
            LinesList.AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => PauseFollowing()), true);
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            player.CurrentSongChanged += Player_CurrentSongChanged;
            await LoadLyrics();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            player.CurrentSongChanged -= Player_CurrentSongChanged;
            timer.Stop();
            song = null; // Lyrics that are still loading are no longer wanted.
        }

        private async void Player_CurrentSongChanged(object? sender, Song? current)
        {
            // Also raised when a song repeats: its lyrics are already here.
            if (current != song || current == null)
            {
                await LoadLyrics();
            }
        }

        private async void RetryButton_Click(object sender, RoutedEventArgs e) => await LoadLyrics();

        private async Task LoadLyrics()
        {
            var loading = song = player.CurrentSong;
            Show(null);
            if (loading == null)
            {
                ShowMessage(player.CurrentStation != null ? "Lyrics aren't available for radio." : "Play a song to see its lyrics.");
                return;
            }
            ShowMessage("Loading lyrics\u2026", isLoading: true);
            try
            {
                var loaded = await SubsonicApiHelper.GetLyrics(loading);
                if (loading != song)
                {
                    return; // Another song started in the meantime.
                }
                if (loaded == null)
                {
                    ShowMessage("This song has no lyrics on the server.");
                    return;
                }
                MessagePanel.Visibility = Visibility.Collapsed;
                Show(loaded);
            }
            catch (Exception ex)
            {
                if (loading == song)
                {
                    ShowMessage(App.DescribeError(ex), canRetry: true);
                }
            }
        }

        private void ShowMessage(string text, bool isLoading = false, bool canRetry = false)
        {
            MessageText.Text = text;
            LoadingRing.IsActive = isLoading;
            LoadingRing.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
            RetryButton.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
            MessagePanel.Visibility = Visibility.Visible;
        }

        private void Show(SongLyrics? newLyrics)
        {
            timer.Stop();
            lyrics = newLyrics;
            lines.Clear();
            LinesList.Items.Clear();
            scrolledTo = -1;
            followAgainAt = default;
            if (lyrics == null)
            {
                return;
            }
            LinesList.IsItemClickEnabled = lyrics.Synced;
            foreach (var line in lyrics.Lines)
            {
                var view = new LineView(line, lyrics.Synced);
                lines.Add(view);
                LinesList.Items.Add(view.Item);
            }
            LinesList.UpdateLayout(); // So the current line can be scrolled to right away.
            if (lyrics.Synced)
            {
                Follow();
                timer.Start();
            }
        }

        /// <summary>Highlights what is being sung now, and keeps it in the middle of the list.</summary>
        private void Follow()
        {
            if (lyrics == null)
            {
                return;
            }
            var position = player.Position;
            for (int i = 0; i < lines.Count; i++)
            {
                lines[i].Update(lyrics.IsCurrent(i, position), position);
            }
            int current = Math.Max(0, lyrics.LineAt(position));
            if (current != scrolledTo && DateTime.UtcNow >= followAgainAt)
            {
                lines[current].Item.StartBringIntoView(new BringIntoViewOptions
                {
                    VerticalAlignmentRatio = 0.5,
                    AnimationDesired = scrolledTo >= 0, // Jump to the current line when the lyrics appear.
                });
                scrolledTo = current;
            }
        }

        private void PauseFollowing()
        {
            followAgainAt = DateTime.UtcNow + ScrollPause;
            scrolledTo = int.MaxValue; // Scroll back afterwards, even if the line is still the same.
        }

        private void LinesList_ItemClick(object sender, ItemClickEventArgs e)
        {
            var clicked = lines.FirstOrDefault(l => ReferenceEquals(l.Item, e.ClickedItem) || ReferenceEquals(l.Item.Content, e.ClickedItem));
            if (clicked?.Line.Start is TimeSpan start)
            {
                player.Position = start;
                followAgainAt = default;
            }
        }

        private sealed class LineView
        {
            private const double FontSize = 20, SecondVoiceFontSize = 16;

            private readonly List<(LyricsVoice Voice, Run Sung, Run Unsung)> voices = [];
            private bool? wasCurrent;

            public LyricsLine Line { get; }
            public ListViewItem Item { get; }

            public LineView(LyricsLine line, bool synced)
            {
                Line = line;
                var panel = new StackPanel();
                foreach (var voice in line.Voices)
                {
                    var sung = new Run();
                    var unsung = new Run { Text = voice.Text };
                    var text = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = synced && voices.Count == 0 ? FontSize : SecondVoiceFontSize,
                        FontWeight = synced ? FontWeights.SemiBold : FontWeights.Normal,
                    };
                    text.Inlines.Add(sung);
                    text.Inlines.Add(unsung);
                    panel.Children.Add(text);
                    voices.Add((voice, sung, unsung));
                }
                Item = new ListViewItem
                {
                    Content = panel,
                    MinHeight = 0,
                    Padding = synced ? new Thickness(12, 8, 12, 8) : new Thickness(12, 2, 12, 2),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                AutomationProperties.SetName(Item, line.Text);
            }

            public void Update(bool current, TimeSpan position)
            {
                if (current != wasCurrent)
                {
                    wasCurrent = current;
                    foreach (var (_, sung, unsung) in voices)
                    {
                        sung.Foreground = Resource("AccentTextFillColorPrimaryBrush");
                        unsung.Foreground = Resource(current ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
                    }
                    AutomationProperties.SetName(Item, current ? $"{Line.Text}, Current line" : Line.Text);
                }
                foreach (var (voice, sung, unsung) in voices)
                {
                    int length = current ? voice.SungLength(position) : 0;
                    if (length != sung.Text.Length)
                    {
                        sung.Text = voice.Text[..length];
                        unsung.Text = voice.Text[length..];
                    }
                }
            }

            private static Brush Resource(string key) => (Brush)Application.Current.Resources[key];
        }
    }
}
