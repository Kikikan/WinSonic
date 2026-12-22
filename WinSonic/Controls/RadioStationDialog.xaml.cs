using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinSonic.Model;
using WinSonic.Model.Api;

namespace WinSonic.Controls
{
    /// <summary>The form to add a radio station or to change one. It stays open while the server refuses.</summary>
    public sealed partial class RadioStationDialog : UserControl
    {
        /// <summary>Subsonic error code: the user isn't allowed to do this.</summary>
        private const int NotAuthorized = 50;
        private readonly RadioStation? station;

        private RadioStationDialog(RadioStation? station, IReadOnlyList<Server> servers)
        {
            InitializeComponent();
            this.station = station;
            ServerBox.ItemsSource = servers;
            ServerBox.SelectedIndex = 0;
            // A station stays on its server.
            ServerBox.Visibility = station == null && servers.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            NameBox.Text = station?.Name ?? "";
            StreamBox.Text = station?.StreamUrl ?? "";
            HomePageBox.Text = station?.HomePageUrl ?? "";
        }

        /// <param name="station">The station to change, or null to add one.</param>
        /// <param name="servers">Where a new station can be added.</param>
        /// <returns>True if it was saved.</returns>
        public static async Task<bool> ShowAsync(XamlRoot root, RadioStation? station, IReadOnlyList<Server> servers)
        {
            var form = new RadioStationDialog(station, servers);
            ContentDialog dialog = new()
            {
                Title = station == null ? "Add station" : "Edit station",
                Content = form,
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = root,
                Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
            };
            dialog.PrimaryButtonClick += async (sender, args) =>
            {
                var deferral = args.GetDeferral();
                sender.IsPrimaryButtonEnabled = false;
                args.Cancel = !await form.Save();
                sender.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        private async Task<bool> Save()
        {
            string name = NameBox.Text.Trim();
            string stream = StreamBox.Text.Trim();
            string homePage = HomePageBox.Text.Trim();
            string? problem = name.Length == 0 ? "Enter a name."
                : RadioStation.WebUri(stream) == null ? "Enter a stream address that starts with http:// or https://."
                : homePage.Length > 0 && RadioStation.WebUri(homePage) == null ? "The homepage has to start with http:// or https://."
                : null;
            if (problem == null)
            {
                try
                {
                    if (station == null)
                    {
                        await SubsonicApiHelper.CreateRadioStation((Server)ServerBox.SelectedItem, name, stream, homePage);
                    }
                    else
                    {
                        await SubsonicApiHelper.UpdateRadioStation(station, name, stream, homePage);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    problem = DescribeError(ex);
                }
            }
            ErrorBar.Message = problem;
            ErrorBar.IsOpen = true;
            return false;
        }

        /// <summary>Why the server didn't change a station, in words for the user.</summary>
        public static string DescribeError(Exception exception) => exception is SubsonicApiException { Code: NotAuthorized }
            ? "Only administrators can change stations on this server."
            : App.DescribeError(exception);
    }
}
