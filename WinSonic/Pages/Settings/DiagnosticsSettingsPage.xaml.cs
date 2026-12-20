using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Storage;
using Windows.System;

namespace WinSonic.Pages.Settings
{
    /// <summary>Help with tracking down problems: turning log files on and finding them.</summary>
    public sealed partial class DiagnosticsSettingsPage : Page
    {
        public DiagnosticsSettingsPage()
        {
            InitializeComponent();
            LoggingToggle.IsOn = App.Current.RoamingSettings.LoggingSettings.Enabled;
        }

        private void LoggingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            // Also raised when the page shows the saved setting.
            if (LoggingToggle.IsOn != App.Current.RoamingSettings.LoggingSettings.Enabled)
            {
                App.Current.SetLogging(LoggingToggle.IsOn);
            }
        }

        private async void OpenLogFolderButton_Click(object sender, RoutedEventArgs e)
        {
            await Launcher.LaunchFolderAsync(ApplicationData.Current.LocalFolder);
        }
    }
}
