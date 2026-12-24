using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using WinSonic.Model.Api;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    /// <summary>Stars that show and change the rating of a song or an album. Hidden while there is none to rate.</summary>
    public sealed partial class RatingStars : UserControl
    {
        private readonly RatingItemFontInfo filled = new() { Glyph = "\uE735", UnsetGlyph = "\uE734" };
        // Without a glyph for the filled stars, the hollow ones behind them show.
        private readonly RatingItemFontInfo hollow = new() { Glyph = " ", UnsetGlyph = "\uE734" };
        // Sent one after the other, so that the last one the user chose is the one that stays.
        private readonly Queue<(IRated Item, int Rating)> waiting = new();
        private bool sending;
        private bool showing;
        private IRated? item;
        private int hovered; // The star under the mouse, from 1, or 0.
        private bool justRated; // The mouse is still on the star that was clicked.

        public RatingStars()
        {
            InitializeComponent();
            stars.ItemInfo = filled;
            // The control marks the event as handled.
            stars.AddHandler(PointerMovedEvent, new PointerEventHandler(Stars_PointerMoved), true);
            stars.AddHandler(PointerExitedEvent, new PointerEventHandler((_, _) => Hover(0)), true);
            Show();
            Loaded += (_, _) =>
            {
                Ratings.Changed -= Ratings_Changed; // Loaded can come twice without Unloaded in between.
                Ratings.Changed += Ratings_Changed;
                Show();
            };
            Unloaded += (_, _) =>
            {
                Ratings.Changed -= Ratings_Changed;
                Hover(0);
            };
        }

        /// <summary>What takes the keyboard focus.</summary>
        internal Microsoft.UI.Xaml.Controls.Control FocusTarget => stars;

        /// <summary>The song or album. Set it again to show a rating that was changed elsewhere.</summary>
        public IRated? Item
        {
            get => item;
            set
            {
                item = value;
                Show();
            }
        }

        private void Ratings_Changed(object? sender, RatingChange change)
        {
            if (item != null && change.ApplyTo(item) && !sending)
            {
                Show();
            }
        }

        private void Show()
        {
            showing = true;
            Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
            stars.Value = item?.Rating > 0 ? item.Rating : -1; // -1 is how the control says "none".
            showing = false;
            ShowHover();
            ToolTipService.SetToolTip(stars, item?.Rating > 0 ? "Click the current rating again to remove it" : null);
        }

        private void Stars_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch)
            {
                return;
            }
            double x = e.GetCurrentPoint(stars).Position.X;
            Hover(Math.Clamp((int)Math.Ceiling(x / stars.ActualWidth * stars.MaxRating), 1, stars.MaxRating));
        }

        private void Hover(int star)
        {
            if (star != hovered)
            {
                hovered = star;
                justRated = false;
                ShowHover();
            }
        }

        // The control itself fills the stars up to the mouse. On the current rating, a click removes it, so there they are
        // hollow. But not right after a click, when the stars show what it did.
        private void ShowHover()
        {
            bool isHollow = hovered > 0 && (justRated ? stars.Value <= 0 : stars.Value == hovered);
            var info = isHollow ? hollow : filled;
            if (stars.ItemInfo != info)
            {
                stars.ItemInfo = info;
            }
        }

        private async void Stars_ValueChanged(RatingControl sender, object args)
        {
            if (showing || item == null)
            {
                return;
            }
            justRated = hovered > 0;
            ShowHover();
            waiting.Enqueue((item, (int)Math.Max(0, sender.Value)));
            if (sending)
            {
                return;
            }
            sending = true;
            try
            {
                while (waiting.TryDequeue(out var next))
                {
                    await Ratings.Set(next.Item, next.Rating);
                }
            }
            finally
            {
                // Also puts the stars back if the server refused or could not be reached.
                waiting.Clear();
                sending = false;
                Show();
            }
        }
    }
}
