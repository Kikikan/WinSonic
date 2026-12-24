using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using WinSonic.Model;
using WinSonic.Model.Api;

namespace WinSonic.Controls
{
    /// <summary>The form to make a public link or to change one. It stays open while the server refuses.</summary>
    public sealed partial class ShareDialog : UserControl
    {
        /// <summary>Subsonic error code: the user isn't allowed to do this.</summary>
        private const int NotAuthorized = 50;
        // The choices in ExpiryBox.
        private const int Never = 0, OneDay = 1, OneWeek = 2, OneMonth = 3, ChosenDay = 4;

        // When the link being changed expires now.
        private readonly DateTimeOffset? current;
        private readonly Func<string, DateTimeOffset?, Task> save;

        private ShareDialog(string description, DateTimeOffset? expires, string? note, Func<string, DateTimeOffset?, Task> save)
        {
            InitializeComponent();
            current = expires;
            this.save = save;
            NoteText.Text = note ?? "";
            NoteText.Visibility = note != null ? Visibility.Visible : Visibility.Collapsed;
            DescriptionBox.Text = description;
            DateBox.Date = expires?.ToLocalTime();
            ExpiryBox.SelectedIndex = expires == null ? Never : ChosenDay;
        }

        /// <returns>Whether a link was made, and the link, which is null if the server didn't say what it made.</returns>
        public static async Task<(bool Created, SharedLink? Link)> CreateAsync(XamlRoot root, Server server, List<string> ids,
            string description, string? note)
        {
            SharedLink? link = null;
            var form = new ShareDialog(description, null, note,
                async (text, expires) => link = await SubsonicApiHelper.CreateShare(server, ids, text, expires));
            bool created = await form.ShowAsync(root, "Share a public link", "Share");
            return (created, link);
        }

        /// <returns>True if it was saved.</returns>
        public static Task<bool> EditAsync(XamlRoot root, SharedLink link) =>
            new ShareDialog(link.Description, link.Expires, null, (text, expires) => SubsonicApiHelper.UpdateShare(link, text, expires))
                .ShowAsync(root, "Edit share", "Save");

        private async Task<bool> ShowAsync(XamlRoot root, string title, string action)
        {
            ContentDialog dialog = new()
            {
                Title = title,
                Content = this,
                PrimaryButtonText = action,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = root,
                Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
            };
            dialog.PrimaryButtonClick += async (sender, args) =>
            {
                var deferral = args.GetDeferral();
                sender.IsPrimaryButtonEnabled = false;
                args.Cancel = !await Save();
                sender.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        private void ExpiryBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            DateBox.Visibility = ExpiryBox.SelectedIndex == ChosenDay ? Visibility.Visible : Visibility.Collapsed;

        private async Task<bool> Save()
        {
            string? problem = null;
            DateTimeOffset? expires = null;
            var now = DateTimeOffset.Now;
            switch (ExpiryBox.SelectedIndex)
            {
                case OneDay:
                    expires = now.AddDays(1);
                    break;
                case OneWeek:
                    expires = now.AddDays(7);
                    break;
                case OneMonth:
                    expires = now.AddMonths(1);
                    break;
                case ChosenDay when DateBox.Date is not DateTimeOffset:
                    problem = "Choose a day.";
                    break;
                case ChosenDay when DateBox.Date?.Date == current?.LocalDateTime.Date:
                    // Not touched, so it keeps its time of day, and an expired link can still get another description.
                    expires = current;
                    break;
                case ChosenDay:
                    expires = new DateTimeOffset(DateBox.Date!.Value.Date.AddDays(1).AddSeconds(-1));
                    problem = expires < now ? "Choose a day that isn't over yet." : null;
                    break;
            }
            if (problem == null)
            {
                try
                {
                    await save(DescriptionBox.Text.Trim(), expires);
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

        /// <summary>Why the server didn't make or change a link, in words for the user.</summary>
        public static string DescribeError(Exception exception) => exception switch
        {
            SubsonicApiException { Code: NotAuthorized } => "Your account isn't allowed to share on this server.",
            HttpRequestException ex when SubsonicApiHelper.IsMissing(ex) => "This server doesn't support sharing, or it is turned off there.",
            _ => App.DescribeError(exception),
        };
    }
}
