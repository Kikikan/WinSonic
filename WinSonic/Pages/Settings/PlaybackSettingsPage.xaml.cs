using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using WinSonic.Controls;
using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.Model.Settings;
using WinSonic.Model.Util;
using WinSonic.ViewModels;

namespace WinSonic.Pages.Settings
{
    /// <summary>How music is played and kept: each server's streaming and download quality, loudness, and the cache.</summary>
    public sealed partial class PlaybackSettingsPage : Page
    {
        /// <summary>The qualities to choose from, with their bitrate limits in kbps; 0 streams the original files.</summary>
        private static readonly (int BitRate, string Name)[] QUALITIES = [(0, "Original"), (320, "High"), (192, "Medium"), (128, "Low")];

        // A smaller cache deletes songs, so a size is applied only once the slider rests, not while it is dragged past.
        private readonly DispatcherTimer cacheSizeTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
        private bool draggingCacheSize;

        public PlaybackSettingsPage()
        {
            InitializeComponent();
            var servers = App.Current.RoamingSettings.ServerSettings.Servers;
            NoServersText.Visibility = servers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            DownloadHeader.Visibility = servers.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            // Names can be the same, and then only the address tells the servers apart.
            string Describe(Server server, string text) => servers.Count(s => s.Name == server.Name) > 1 ? server.Description : text;
            foreach (var server in servers)
            {
                ServerList.Children.Add(new SettingBar
                {
                    IconGlyph = "\uE8D6",
                    Title = server.Name,
                    Description = Describe(server, "Lower quality uses less data"),
                    Content = QualityBox($"Quality of {server.Name}", server.MaxBitRate, bitRate =>
                    {
                        server.MaxBitRate = bitRate;
                        SaveServers();
                        App.Current.Player.ApplyQuality();
                    }),
                });
                DownloadServerList.Children.Add(new SettingBar
                {
                    IconGlyph = "\uE896",
                    Title = server.Name,
                    Description = Describe(server, "Applies to new downloads"),
                    Content = QualityBox($"Download quality of {server.Name}", server.DownloadMaxBitRate, bitRate =>
                    {
                        server.DownloadMaxBitRate = bitRate;
                        SaveServers();
                    }),
                });
            }
            var modes = EnumExtensions.GetDisplayItems<ReplayGainMode>();
            ReplayGainBox.ItemsSource = modes;
            ReplayGainBox.SelectedItem = modes.Find(m => m.Value == App.Current.RoamingSettings.PlayerSettings.ReplayGain);
            SetUpCacheSizeSlider();
            ShowCacheSize();
            App.Current.Songs.Changed += Songs_Changed;
            App.Current.Player.CurrentSongChanged += Player_CurrentSongChanged;
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            App.Current.Songs.Changed -= Songs_Changed;
            App.Current.Player.CurrentSongChanged -= Player_CurrentSongChanged;
            if (cacheSizeTimer.IsEnabled)
            {
                ApplyCacheSize(); // Left right after choosing.
            }
        }

        private void ReplayGainBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ReplayGainBox.SelectedItem is not EnumDisplayItem<ReplayGainMode> { Value: var mode })
            {
                return;
            }
            ReplayGainBar.Description = mode switch
            {
                ReplayGainMode.Auto => "By album where songs of the same album follow each other in the queue, otherwise by track",
                ReplayGainMode.Track => "Every song is about as loud as the others",
                ReplayGainMode.Album => "Every album is about as loud as the others, and its quiet songs stay quiet",
                _ => "Songs play as they are",
            };
            if (mode != App.Current.RoamingSettings.PlayerSettings.ReplayGain) // Showing the saved mode isn't a change.
            {
                App.Current.SetReplayGain(mode);
            }
            ShowMissingReplayGain();
        }

        private void Player_CurrentSongChanged(object? sender, Song? e) => ShowMissingReplayGain();

        private void ShowMissingReplayGain()
        {
            NoReplayGainBar.IsOpen = App.Current.Player.ReplayGain != ReplayGainMode.Off
                && App.Current.Player.CurrentSong is Song song && !Loudness.HasValues(song);
        }

        private void Songs_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowCacheSize);

        private void SetUpCacheSizeSlider()
        {
            CacheSizeSlider.Maximum = CacheScale.Sizes.Count - 1;
            CacheSizeSlider.Value = CacheScale.ToPosition(App.Current.RoamingSettings.StorageSettings.CacheLimitMb);
            for (int i = 0; i < CacheScale.Sizes.Count; i++)
            {
                const double width = 40;
                CacheScaleLabels.Children.Add(new TextBlock
                {
                    Text = i == 0 ? "Off" : $"{CacheScale.Sizes[i] / 1024.0:0.#}",
                    FontSize = 11,
                    Opacity = 0.7,
                    Width = width,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(GetSliderOffset(i) - width / 2, 0, -width, 0),
                });
            }
            cacheSizeTimer.Stop(); // Showing the saved size isn't a change.
            cacheSizeTimer.Tick += (_, _) =>
            {
                if (!draggingCacheSize)
                {
                    ApplyCacheSize();
                }
            };
            // The slider handles these itself, so ask for handled ones too.
            CacheSizeSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => draggingCacheSize = true), true);
            CacheSizeSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => draggingCacheSize = false), true);
        }

        private int ChosenCacheMb => CacheScale.ToMegabytes(CacheSizeSlider.Value);

        /// <summary>How far from the slider's left edge the middle of its thumb is at a position.</summary>
        private double GetSliderOffset(double position)
        {
            const double thumb = 18, width = 300; // The thumb's size in Windows' style, and the slider's in the XAML.
            return thumb / 2 + position / CacheSizeSlider.Maximum * (width - thumb);
        }

        private void CacheSizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            ShowCacheSize();
            cacheSizeTimer.Stop();
            cacheSizeTimer.Start();
        }

        private void ApplyCacheSize()
        {
            cacheSizeTimer.Stop();
            if (ChosenCacheMb != App.Current.RoamingSettings.StorageSettings.CacheLimitMb)
            {
                App.Current.SetCacheLimit(ChosenCacheMb);
                ShowCacheSize();
            }
        }

        private void ShowCacheSize()
        {
            long used = App.Current.Songs.CacheSize;
            long limit = ChosenCacheMb * 1024L * 1024;
            // Not applied yet if the slider was just moved, so this can still be undone.
            long over = App.Current.Songs.GetSizeOver(limit);
            string limitText = limit == 0 ? "Off" : $"{ChosenCacheMb / 1024.0:0.#} GB";
            CacheSizeText.Text = limitText;
            CacheSizeBar.Description = over > 0 ? $"{DownloadsPage.FormatSize(used)} used. Removes {DownloadsPage.FormatSize(over)} of songs"
                : used == 0 ? "Empty"
                : limit == 0 ? $"{DownloadsPage.FormatSize(used)} used"
                : $"{DownloadsPage.FormatSize(used)} of {limitText} used ({(used * 100 < limit ? "less than 1" : used * 100 / limit)}%)";
            AutomationProperties.SetName(CacheSizeSlider, $"Maximum cache size, {limitText}");
            AutomationProperties.SetHelpText(CacheSizeSlider, CacheSizeBar.Description);

            // Solid for the songs that stay, hollow for those that go. Not split at the thumb: whole songs are removed,
            // and the playing one stays.
            var (kept, removed) = CacheScale.GetBar(used, over, GetSliderOffset(1) - GetSliderOffset(0));
            CacheBar.Margin = new(GetSliderOffset(0), 0, 0, 0);
            CacheUsedBar.Width = kept;
            CacheOverBar.Width = removed;
            CacheUsedBar.CornerRadius = over > 0 ? new(4, 0, 0, 4) : new(4);
            CacheOverBar.CornerRadius = kept > 0 ? new(0, 4, 4, 0) : new(4);
            CacheOverBar.BorderThickness = new(kept > 0 ? 0 : 2, 2, 2, 2);
            ClearCacheButton.IsEnabled = used > 0;
        }

        private async void OpenCacheFolderButton_Click(object sender, RoutedEventArgs e) => await App.OpenFolder(App.Current.Songs.CacheFolder);

        private void ClearCacheButton_Click(object sender, RoutedEventArgs e) => App.Current.Songs.ClearCache();

        private static void SaveServers()
        {
            var settings = App.Current.RoamingSettings;
            settings.SaveSetting(settings.ServerSettings);
        }

        private static ComboBox QualityBox(string name, int current, Action<int> choose)
        {
            List<(int BitRate, string Name)> qualities = [.. QUALITIES];
            if (!qualities.Any(q => q.BitRate == current))
            {
                // A limit saved when there were more to choose from: shown as it is until another one is picked.
                qualities.Add((current, $"{current} kbps"));
            }
            var box = new ComboBox
            {
                Width = 160,
                Margin = new Thickness(16, 0, 0, 0),
                ItemsSource = qualities.Select(q => q.Name).ToList(),
                SelectedIndex = qualities.FindIndex(q => q.BitRate == current),
            };
            AutomationProperties.SetName(box, name);
            box.SelectionChanged += (_, _) => choose(qualities[box.SelectedIndex].BitRate);
            return box;
        }
    }
}
