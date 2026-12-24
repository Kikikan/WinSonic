using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using Windows.Media.Playback;
using WinSonic.Model.Api;
using WinSonic.Player;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    /// <summary>
    /// Playback controls for music: previous, play/pause, next, shuffle, repeat, a seek bar with times, the playing
    /// song's heart and the volume. While the radio is on, there is also a button to stop it. <see cref="Compact"/> leaves out
    /// all but the transport and seek bar, and <see cref="Stacked"/> makes it narrow enough for the home page's card.
    /// </summary>
    public sealed partial class PlayerBar : UserControl
    {
        private readonly PlayerService player = App.Current.Player;
        // Moves the seek bar along while the bar is shown; the player's own position events come from another thread
        // many times a second.
        private readonly DispatcherTimer positionTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        // One seek per click, drag or burst of key presses; see SeekGesture.
        private readonly SeekGesture seekGesture = new();
        // Seeks for key presses, once they stop coming.
        private readonly DispatcherTimer keySeekTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
        // After a seek the player reports the old position for a moment: keep showing the new one meanwhile.
        private DateTime showSeekTargetUntil;
        // Set while the code moves a slider, so that isn't taken for the user moving it.
        private bool updating;

        public PlayerBar()
        {
            InitializeComponent();
            positionTimer.Tick += (_, _) => UpdatePosition();
            SeekSlider.ThumbToolTipValueConverter = new TimeConverter();
            // The slider handles pointer input itself, so these only run with handledEventsToo.
            SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => seekGesture.PointerPressed()), true);
            SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => seekGesture.PointerReleased(SeekSlider.Value)), true);
            SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => seekGesture.PointerReleased(SeekSlider.Value)), true);
            keySeekTimer.Tick += (_, _) => { keySeekTimer.Stop(); seekGesture.Flush(); };
            seekGesture.Seek += seconds =>
            {
                player.Position = TimeSpan.FromSeconds(seconds);
                showSeekTargetUntil = DateTime.UtcNow.AddMilliseconds(700);
            };
        }

        /// <summary>Only the transport buttons and the seek bar, for small windows such as the mini player.</summary>
        public bool Compact
        {
            get => SidePanel.Visibility == Visibility.Collapsed;
            set
            {
                SidePanel.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                ShuffleButton.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private bool stacked;

        /// <summary>Everything the bar has, with the heart and the volume below the seek bar instead of beside it.</summary>
        public bool Stacked
        {
            get => stacked;
            set
            {
                stacked = value;
                Grid.SetRow(SidePanel, value ? 1 : 0);
                Grid.SetColumn(SidePanel, value ? 0 : 1);
                Grid.SetColumnSpan(SidePanel, value ? 2 : 1);
                Grid.SetColumnSpan(MainPanel, value ? 2 : 1);
                VolumeSlider.Width = value ? double.NaN : 110;
                UpdateButtons();
            }
        }

        private bool isCopy;

        /// <summary>
        /// Only a picture of the controls, for <see cref="PlayerFlight"/>: it can't be reached, and shows the player's
        /// state as of the last <see cref="Refresh"/>.
        /// </summary>
        public bool IsCopy
        {
            get => isCopy;
            set
            {
                isCopy = value;
                foreach (var control in (Control[])[ShuffleButton, PreviousButton, PlayPauseButton, NextButton, RepeatButton, StopRadioButton,
                    SeekSlider, FavouriteButton, MuteButton, VolumeSlider])
                {
                    control.IsTabStop = !value;
                }
                foreach (var element in (FrameworkElement[])[ShuffleButton, PreviousButton, PlayPauseButton, NextButton, RepeatButton,
                    StopRadioButton, ElapsedText, SeekSlider, DurationText, FavouriteButton, MuteButton, VolumeSlider])
                {
                    AutomationProperties.SetAccessibilityView(element, value ? AccessibilityView.Raw : AccessibilityView.Content);
                }
            }
        }

        /// <summary>Shows the player's current state. Only a copy needs it, as others follow the player.</summary>
        internal void Refresh() => UpdateAll();

        /// <summary>
        /// The visible buttons and times, and the parts of the sliders, by a name that is the same in every player bar.
        /// </summary>
        internal IEnumerable<(string Name, FrameworkElement Part)> GetParts()
        {
            foreach (var element in (FrameworkElement[])[ShuffleButton, PreviousButton, PlayPauseButton, NextButton, RepeatButton,
                StopRadioButton, ElapsedText, DurationText, FavouriteButton, MuteButton])
            {
                if (element.Visibility == Visibility.Visible)
                {
                    yield return (element.Name, element);
                }
            }
            foreach (var slider in (Slider[])[SeekSlider, VolumeSlider])
            {
                // The names are from the slider's template.
                foreach (string name in (string[])["HorizontalTrackRect", "HorizontalDecreaseRect", "HorizontalThumb"])
                {
                    if (AlbumFlight.Find<FrameworkElement>(slider, name) is FrameworkElement part)
                    {
                        yield return ($"{slider.Name}.{name}", part);
                    }
                }
            }
        }

        private void PlayerBar_Loaded(object sender, RoutedEventArgs e)
        {
            if (IsCopy)
            {
                return;
            }
            // Unsubscribe first: Loaded can come twice without Unloaded in between.
            Unsubscribe();
            player.IsPlayingChanged += Player_IsPlayingChanged;
            player.CurrentSongChanged += Player_CurrentSongChanged;
            player.QueueChanged += Player_QueueChanged;
            player.RepeatModeChanged += Player_RepeatModeChanged;
            player.MediaPlayer.VolumeChanged += MediaPlayer_VolumeChanged;
            player.IsMutedChanged += Player_IsMutedChanged;
            Favourites.Changed += Favourites_Changed;
            UpdateAll();
            positionTimer.Start();
        }

        private void PlayerBar_Unloaded(object sender, RoutedEventArgs e)
        {
            Unsubscribe();
            positionTimer.Stop();
            keySeekTimer.Stop();
        }

        private void Unsubscribe()
        {
            player.IsPlayingChanged -= Player_IsPlayingChanged;
            player.CurrentSongChanged -= Player_CurrentSongChanged;
            player.QueueChanged -= Player_QueueChanged;
            player.RepeatModeChanged -= Player_RepeatModeChanged;
            player.MediaPlayer.VolumeChanged -= MediaPlayer_VolumeChanged;
            player.IsMutedChanged -= Player_IsMutedChanged;
            Favourites.Changed -= Favourites_Changed;
        }

        private void Player_IsPlayingChanged(object? sender, EventArgs e) => UpdatePlayPause();
        private void Player_CurrentSongChanged(object? sender, Song? e) => UpdateAll();
        private void Player_QueueChanged(object? sender, EventArgs e) => UpdateButtons();
        private void Player_RepeatModeChanged(object? sender, EventArgs e) => UpdateRepeat();
        private void Favourites_Changed(object? sender, FavouriteChange e) => UpdateFavourite();
        private void Player_IsMutedChanged(object? sender, EventArgs e) => UpdateVolume();
        // From a background thread.
        private void MediaPlayer_VolumeChanged(MediaPlayer sender, object args) => DispatcherQueue.TryEnqueue(UpdateVolume);

        private void UpdateAll()
        {
            UpdatePlayPause();
            UpdateButtons();
            UpdateRepeat();
            UpdateFavourite();
            UpdateVolume();
            UpdatePosition();
        }

        private void UpdatePlayPause()
        {
            bool playing = player.IsPlaying;
            PlayPauseIcon.Glyph = playing ? "" : "";
            string name = playing ? "Pause" : "Play";
            AutomationProperties.SetName(PlayPauseButton, name);
            ToolTipService.SetToolTip(PlayPauseButton, $"{name} (Space)");
        }

        private void UpdateButtons()
        {
            bool hasQueue = player.Queue.Count > 0;
            bool radio = player.CurrentStation != null;
            PlayPauseButton.IsEnabled = hasQueue || radio;
            PreviousButton.IsEnabled = player.CurrentSong != null;
            NextButton.IsEnabled = player.CurrentSong != null;
            ShuffleButton.IsEnabled = hasQueue && !radio;
            RepeatButton.IsEnabled = !radio;
            StopRadioButton.Visibility = radio ? Visibility.Visible : Visibility.Collapsed;
            if (!Compact)
            {
                // Stacked, there is no room for both, and nothing to shuffle on the radio.
                ShuffleButton.Visibility = Stacked && radio ? Visibility.Collapsed : Visibility.Visible;
            }
            SeekSlider.IsEnabled = player.CurrentSong != null;
        }

        private void UpdateRepeat()
        {
            var (glyph, text) = player.RepeatMode switch
            {
                RepeatMode.ALL => ("", "Repeat: all"),
                RepeatMode.ONE => ("", "Repeat: one"),
                _ => ("", "Repeat: off"),
            };
            RepeatIcon.Glyph = glyph;
            RepeatButton.IsChecked = player.RepeatMode != RepeatMode.OFF;
            AutomationProperties.SetName(RepeatButton, text);
            ToolTipService.SetToolTip(RepeatButton, text);
        }

        private void UpdateFavourite()
        {
            var song = player.CurrentSong;
            FavouriteButton.IsEnabled = song != null;
            bool favourite = song?.IsFavourite == true;
            FavouriteIcon.Glyph = favourite ? "" : "";
            string name = favourite ? "Remove from Favourites" : "Add to Favourites";
            AutomationProperties.SetName(FavouriteButton, name);
            ToolTipService.SetToolTip(FavouriteButton, $"{name} (Ctrl+L)");
        }

        private void UpdateVolume()
        {
            var media = player.MediaPlayer;
            updating = true;
            VolumeSlider.Value = Math.Round(media.Volume * 100);
            updating = false;
            VolumeIcon.Glyph = player.IsMuted ? "" : media.Volume switch
            {
                0 => "",
                < 0.34 => "",
                < 0.67 => "",
                _ => "",
            };
            AutomationProperties.SetName(MuteButton, player.IsMuted ? "Unmute" : "Mute");
            ToolTipService.SetToolTip(MuteButton, player.IsMuted ? "Unmute" : "Mute");
        }

        private void UpdatePosition()
        {
            var duration = player.Duration;
            DurationText.Text = player.CurrentStation != null ? "Live" : Format(duration);
            if (seekGesture.IsActive || DateTime.UtcNow < showSeekTargetUntil)
            {
                return; // Show where the user is going, not where the song is.
            }
            var position = player.CurrentSong == null ? TimeSpan.Zero : player.Position;
            updating = true;
            SeekSlider.Maximum = Math.Max(1, duration.TotalSeconds);
            SeekSlider.Value = Math.Min(position.TotalSeconds, SeekSlider.Maximum);
            updating = false;
            ElapsedText.Text = Format(position);
        }

        private void SeekSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (updating)
            {
                return;
            }
            ElapsedText.Text = Format(TimeSpan.FromSeconds(e.NewValue));
            seekGesture.ValueChanged(e.NewValue);
            keySeekTimer.Stop();
            keySeekTimer.Start();
        }

        private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!updating)
            {
                player.MediaPlayer.Volume = e.NewValue / 100;
                player.IsMuted = false;
            }
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e) => player.TogglePlayPause();
        private void PreviousButton_Click(object sender, RoutedEventArgs e) => player.Previous();
        private void NextButton_Click(object sender, RoutedEventArgs e) => player.Next();
        private void StopRadioButton_Click(object sender, RoutedEventArgs e) => player.StopRadio();
        private void ShuffleButton_Click(object sender, RoutedEventArgs e) => player.ShuffleUpcoming();
        private void MuteButton_Click(object sender, RoutedEventArgs e) => player.IsMuted = !player.IsMuted;

        private void RepeatButton_Click(object sender, RoutedEventArgs e)
        {
            player.RepeatMode = player.RepeatMode switch
            {
                RepeatMode.OFF => RepeatMode.ALL,
                RepeatMode.ALL => RepeatMode.ONE,
                _ => RepeatMode.OFF,
            };
            UpdateRepeat(); // The toggle button flipped itself; show the mode instead.
        }

        private async void FavouriteButton_Click(object sender, RoutedEventArgs e)
        {
            if (player.CurrentSong is Song song)
            {
                await Favourites.Toggle(song);
            }
        }

        /// <summary>A position or length as people read it, e.g. 3:05 or 1:15:00.</summary>
        public static string Format(TimeSpan time) => SongListViewModel.FormatDuration((int)Math.Max(0, time.TotalSeconds));

        /// <summary>Shows the seek bar's tooltip as a time instead of a number of seconds.</summary>
        private sealed class TimeConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, string language) =>
                Format(TimeSpan.FromSeconds(value is double seconds ? seconds : 0));

            public object ConvertBack(object value, Type targetType, object parameter, string language) =>
                throw new NotSupportedException();
        }
    }
}
