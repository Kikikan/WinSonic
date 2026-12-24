using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    /// <summary>
    /// The rating in a row of a song table. While the mouse is over the row, it shows all five stars, and a click on one
    /// rates the song. Not by touch, which can't show the empty stars first; the song's menu is for that and the keyboard.
    /// </summary>
    public sealed partial class StarCell : StackPanel, IGridTableCell
    {
        private const string StarGlyph = "\uE734";
        private static readonly uint DoubleClickTime = new Windows.UI.ViewManagement.UISettings().DoubleClickTime;
        private const string FilledStarGlyph = "\uE735";

        private IRated? item;
        private bool rowHovered;
        private (IRated? Item, int Rating, long Time) lastTap;
        private int hovered; // The star under the mouse, from 1, or 0.
        private bool justRated; // The mouse is still on the star that was clicked.
        private int? sending; // The rating on its way to the server.

        public StarCell()
        {
            Orientation = Orientation.Horizontal;
            Margin = new Thickness(6, 0, 0, 0);
            HorizontalAlignment = HorizontalAlignment.Left;
            for (int i = 1; i <= 5; i++)
            {
                int rating = i;
                var star = new Border
                {
                    Width = 20,
                    Height = 36,
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), // Clickable around the star, too.
                    Child = new TextBlock
                    {
                        FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                // Screen readers get the rating from the row's name.
                AutomationProperties.SetAccessibilityView(star.Child, AccessibilityView.Raw);
                star.PointerEntered += (_, e) =>
                {
                    hovered = IsMouse(e.Pointer.PointerDeviceType) ? rating : 0;
                    justRated = false;
                    Draw();
                };
                star.PointerExited += (_, _) => { hovered = 0; justRated = false; Draw(); };
                star.Tapped += Star_Tapped;
                Children.Add(star);
            }
            ActualThemeChanged += (_, _) => Draw();
        }

        public void Show(object item)
        {
            if (this.item != item)
            {
                justRated = false;
                sending = null;
            }
            this.item = (IRated)item;
            Draw();
        }

        public void SetRowHovered(bool value)
        {
            rowHovered = value;
            Draw();
        }

        public bool TakesInput(Microsoft.UI.Input.PointerDeviceType device) => IsMouse(device);

        private static bool IsMouse(Microsoft.UI.Input.PointerDeviceType device) => device != Microsoft.UI.Input.PointerDeviceType.Touch;

        private async void Star_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (item != null && IsMouse(e.PointerDeviceType))
            {
                int rating = Children.IndexOf((UIElement)sender) + 1;
                // Both clicks of a double-click arrive here: the second must not take back the rating of the first.
                long now = Environment.TickCount64;
                bool again = lastTap.Item == item && lastTap.Rating == rating && now - lastTap.Time <= DoubleClickTime;
                lastTap = (item, rating, now);
                if (again)
                {
                    return;
                }
                justRated = true;
                sending = rating == item.Rating ? 0 : rating;
                Draw();
                try
                {
                    await Ratings.Set(item, sending.Value);
                }
                finally
                {
                    sending = null;
                    Draw();
                }
            }
        }

        private void Draw()
        {
            int rating = sending ?? item?.Rating ?? 0;
            // What a click would do: on the current rating, it removes it. Right after a click, what that did.
            int filled = hovered == 0 || justRated ? rating : hovered == rating ? 0 : hovered;
            for (int i = 1; i <= 5; i++)
            {
                var border = (Border)Children[i - 1];
                var star = (TextBlock)border.Child;
                bool isFilled = i <= filled;
                star.Text = isFilled ? FilledStarGlyph : rowHovered ? StarGlyph : "";
                star.Foreground = (Brush)Application.Current.Resources[isFilled ? "AccentFillColorDefaultBrush" : "TextFillColorSecondaryBrush"];
                ToolTipService.SetToolTip(border, i == rating ? "Remove rating" : i == 1 ? "Rate 1 star" : $"Rate {i} stars");
            }
        }
    }
}
