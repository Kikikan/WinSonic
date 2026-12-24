using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using System;

namespace WinSonic.Controls
{
    /// <summary>Builds the items of right-click menus, so they all look alike.</summary>
    internal static class MenuItems
    {
        public static MenuFlyoutItem Item(string text, string glyph, Action click)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => click();
            return item;
        }

        public static MenuFlyoutItem Item(string text, IconElement icon, Action click)
        {
            var item = Item(text, "", click);
            item.Icon = icon;
            return item;
        }

        public static IconElement PlayNextIcon() => PathIcon("PlayNextIcon");
        public static IconElement AddToQueueIcon() => PathIcon("AddToQueueIcon");

        private static PathIcon PathIcon(string key) =>
            new() { Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), Application.Current.Resources[key]) };

        public const string PlayGlyph = "\uE768";
        public const string ShuffleGlyph = "\uE8B1";
        public const string HeartGlyph = "\uEB51";
        public const string FilledHeartGlyph = "\uEB52";
        public const string AddToPlaylistGlyph = "\uEA37";
        public const string DownloadGlyph = "\uE896";
        public const string DeleteGlyph = "\uE74D";
        public const string ShareGlyph = "\uE72D";
        public const string EditGlyph = "\uE70F";
        public const string CopyGlyph = "\uE8C8";
        public const string BrowserGlyph = "\uE774";
        public const string RemoveGlyph = "\uE738";
    }
}
