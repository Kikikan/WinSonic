using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System.Collections.Generic;
using System.Linq;
using WinSonic.Controls;
using WinSonic.Model;

namespace WinSonic.Pages.Settings
{
    /// <summary>How music is played: the streaming quality of each server.</summary>
    public sealed partial class PlaybackSettingsPage : Page
    {
        /// <summary>The qualities to choose from, with their bitrate limits in kbps; 0 streams the original files.</summary>
        private static readonly (int BitRate, string Name)[] QUALITIES = [(0, "Original"), (320, "High"), (192, "Medium"), (128, "Low")];

        public PlaybackSettingsPage()
        {
            InitializeComponent();
            var servers = App.Current.RoamingSettings.ServerSettings.Servers;
            NoServersText.Visibility = servers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var server in servers)
            {
                ServerList.Children.Add(new SettingBar
                {
                    IconGlyph = "\uE8D6",
                    Title = server.Name,
                    Description = server.Description,
                    Content = QualityBox(server),
                });
            }
        }

        private static ComboBox QualityBox(Server server)
        {
            List<(int BitRate, string Name)> qualities = [.. QUALITIES];
            if (!qualities.Any(q => q.BitRate == server.MaxBitRate))
            {
                // A limit saved when there were more to choose from: shown as it is until another one is picked.
                qualities.Add((server.MaxBitRate, $"{server.MaxBitRate} kbps"));
            }
            var box = new ComboBox
            {
                Width = 160,
                Margin = new Thickness(16, 0, 0, 0),
                ItemsSource = qualities.Select(q => q.Name).ToList(),
                SelectedIndex = qualities.FindIndex(q => q.BitRate == server.MaxBitRate),
            };
            AutomationProperties.SetName(box, $"Quality of {server.Name}");
            box.SelectionChanged += (_, _) =>
            {
                var settings = App.Current.RoamingSettings;
                server.MaxBitRate = qualities[box.SelectedIndex].BitRate;
                settings.SaveSetting(settings.ServerSettings);
                App.Current.Player.ApplyQuality();
            };
            return box;
        }
    }
}
