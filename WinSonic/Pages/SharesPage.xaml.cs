using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinSonic.Controls;
using WinSonic.Model;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.Persistence;
using static WinSonic.Controls.MenuItems;

namespace WinSonic.Pages
{
    /// <summary>The user's public links on the servers, to copy and to manage.</summary>
    public sealed partial class SharesPage : Page
    {
        private readonly RoamingSettings roamingSettings = App.Current.RoamingSettings;
        // Counts refreshes, so that an older one that answers late is dropped.
        private int refreshes;
        // The servers where the user may share, and so change links.
        private List<Server> allowed = [];

        public SharesPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            ShareGridTable.Columns = new List<GridTableColumn> {
                GridTableColumn.For<SharedLink>("Name", new GridLength(4, GridUnitType.Star), s => s.Name),
                GridTableColumn.For<SharedLink>("Contents", new GridLength(2, GridUnitType.Star), s => s.Contents),
                GridTableColumn.For<SharedLink>("Expires", new GridLength(2, GridUnitType.Star), DescribeExpiry,
                    s => s.Expires ?? DateTimeOffset.MaxValue),
                GridTableColumn.For<SharedLink>("Visits", new GridLength(80, GridUnitType.Pixel), s => s.VisitCount.ToString("N0"), s => s.VisitCount),
                GridTableColumn.For<SharedLink>("Server", new GridLength(2, GridUnitType.Star), s => s.Server.Name),
            };
        }

        private static string DescribeExpiry(SharedLink link) => link.Expires is not DateTimeOffset expires ? "Never"
            : expires <= DateTimeOffset.Now ? "Expired"
            : expires.LocalDateTime.ToString("g");

        // Every time: links are made on other pages.
        private async void Page_Loaded(object sender, RoutedEventArgs e) => await Refresh();

        private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await Refresh();

        private async Task Refresh()
        {
            int refresh = ++refreshes;
            var servers = roamingSettings.ServerSettings.ActiveServers;
            RefreshButton.IsEnabled = true;
            if (servers.Count == 0)
            {
                ShareGridTable.ItemsSource = new List<SharedLink>();
                ShareGridTable.ShowMessage("No server is set up yet.", "Add a server", () => App.Current.Window?.OpenSettings());
                return;
            }
            RefreshButton.IsEnabled = false;
            ShareGridTable.ShowLoading();
            List<SharedLink> links = [];
            List<string> failures = [];
            List<Server> mayShare = [];
            foreach (var server in servers)
            {
                bool may = await server.MayShare(askAgain: true);
                if (may)
                {
                    mayShare.Add(server);
                }
                try
                {
                    links.AddRange(await SubsonicApiHelper.GetShares(server));
                }
                catch (SubsonicApiException) when (!may)
                {
                    // As expected. Others still list the links made earlier, to delete them.
                }
                catch (Exception ex)
                {
                    failures.Add($"{server.Name}: {ShareDialog.DescribeError(ex)}");
                }
            }
            if (refresh != refreshes)
            {
                return;
            }
            RefreshButton.IsEnabled = true;
            allowed = mayShare;
            ShareGridTable.EmptyText = mayShare.Count > 0
                ? "Nothing shared yet. Create a public link with \u201cShare\u2026\u201d in the menu of a song or an album."
                : "Sharing is turned off on your server, or your account isn't allowed to share.";
            ShareGridTable.ItemsSource = links;
            if (failures.Count > 0 && links.Count == 0)
            {
                ShareGridTable.ShowMessage(string.Join("\n", failures), "Retry", async () => await Refresh());
                return;
            }
            ShareGridTable.ClearMessage();
            if (failures.Count > 0)
            {
                App.Current.Window?.ShowNotice(string.Join("\n", failures));
            }
        }

        private FlyoutBase ShareGridTable_RowRightTapped(object sender, RowEvent e)
        {
            var link = (SharedLink)e.Item;
            var menu = new MenuFlyout();
            if (link.LinkUri is Uri uri)
            {
                menu.Items.Add(Item("Copy Link", CopyGlyph, () => Sharing.Copy(link)));
                menu.Items.Add(Item("Open in Browser", BrowserGlyph, async () => await Windows.System.Launcher.LaunchUriAsync(uri)));
                menu.Items.Add(new MenuFlyoutSeparator());
            }
            if (link.HasSongs)
            {
                menu.Items.Add(Item("Play Now", PlayGlyph, async () => SongCollectionMenu.PlayNow(await SubsonicApiHelper.GetSongs(link))));
                menu.Items.Add(Item("Add to Queue", AddToQueueIcon(), async () => SongCollectionMenu.AddToQueue(await SubsonicApiHelper.GetSongs(link))));
                menu.Items.Add(new MenuFlyoutSeparator());
            }
            if (allowed.Contains(link.Server))
            {
                menu.Items.Add(Item("Edit", EditGlyph, async () => await Edit(link)));
            }
            menu.Items.Add(Item("Delete", DeleteGlyph, async () => await Delete(link)));
            return menu;
        }

        private async Task Edit(SharedLink link)
        {
            if (await ShareDialog.EditAsync(XamlRoot, link))
            {
                await Refresh();
            }
        }

        private async Task Delete(SharedLink link)
        {
            var dialog = DeleteConfirmationContentDialog.CreateDialog(XamlRoot);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
            try
            {
                await SubsonicApiHelper.DeleteShare(link);
            }
            catch (Exception ex)
            {
                App.Current.Window?.ShowNotice(ShareDialog.DescribeError(ex), "Could not delete the share");
                return;
            }
            await Refresh();
        }
    }
}
