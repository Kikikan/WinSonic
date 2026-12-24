using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using WinSonic.Model;
using WinSonic.Model.Api;
using static WinSonic.Controls.MenuItems;

namespace WinSonic.Controls
{
    /// <summary>Making and copying public links, from menus and command bars.</summary>
    internal static class Sharing
    {
        /// <summary>Adds "Share…" to the end of a menu, unless the server says that the user may not share.</summary>
        public static void AddShareItem(this MenuFlyout menu, ApiObject obj, Page page)
        {
            var item = Item("Share…", ShareGlyph, async () => await Share(page.XamlRoot, obj.Server, [obj.Id]));
            menu.Items.Add(item);
            HideUnlessAllowed(item, obj.Server);
        }

        // The menu opens at once. The server is only asked the first time; until it answers, the item is there.
        private static async void HideUnlessAllowed(MenuFlyoutItem item, Server server)
        {
            if (!await server.MayShare())
            {
                item.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>Asks for the details, makes the link and copies it.</summary>
        /// <param name="ids">Songs, or an album.</param>
        /// <param name="description">A suggestion.</param>
        /// <param name="note">Something to know before sharing.</param>
        public static async Task Share(XamlRoot root, Server server, List<string> ids, string description = "", string? note = null)
        {
            var (created, link) = await ShareDialog.CreateAsync(root, server, ids, description, note);
            if (!created)
            {
                return;
            }
            if (link?.LinkUri == null)
            {
                App.Current.Window?.ShowNotice("The server made the link but sent no usable address for it. Look for it on the Shares page.", "Shared");
                return;
            }
            Copy(link, link.Expires is DateTimeOffset expires ? $"\nIt works until {expires.LocalDateTime:g}." : "\nIt doesn't expire.");
        }

        /// <summary>Copies the address of a link that has one, and says so.</summary>
        public static void Copy(SharedLink link, string details = "")
        {
            try
            {
                var data = new DataPackage();
                data.SetText(link.Url);
                Clipboard.SetContent(data);
            }
            catch (COMException)
            {
                // Another program is using the clipboard.
                App.Current.Window?.ShowNotice(link.Url + details, "The link could not be copied");
                return;
            }
            App.Current.Window?.ShowNotice(link.Url + details, "Link copied", InfoBarSeverity.Success);
        }
    }
}
