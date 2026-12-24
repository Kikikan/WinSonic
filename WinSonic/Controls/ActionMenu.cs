using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using WinSonic.Model.Api;

namespace WinSonic.Controls
{
    /// <summary>
    /// The right-click menu of something that can be played: the main commands as icons with labels, then optionally stars
    /// to rate it, then the other commands. A command bar flyout can't show two rows of its own above its list.
    /// </summary>
    public sealed partial class ActionMenu : Flyout
    {
        private readonly ActionMenuPanel panel = new();

        public ActionMenu()
        {
            Content = panel;
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft;
            ShouldConstrainToRootBounds = false; // Like other menus, it may reach beyond a small window.
            var style = new Style(typeof(FlyoutPresenter)) { BasedOn = (Style)Application.Current.Resources["DefaultFlyoutPresenterStyle"] };
            style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.PaddingProperty, new Thickness(4)));
            style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 480d));
            FlyoutPresenterStyle = style;
            panel.Chosen += (_, _) => Hide();
        }

        /// <summary>Adds one of the main commands.</summary>
        public void AddMain(string label, IconElement icon, Action click) => panel.AddMain(label, icon, click);

        public void AddMain(string label, string glyph, Action click) => AddMain(label, new FontIcon { Glyph = glyph }, click);

        /// <summary>Adds the heart, which is filled for a favourite.</summary>
        public void AddFavourite(bool isFavourite, Action toggle)
        {
            var button = panel.AddMain("Favourite", new FontIcon { Glyph = isFavourite ? MenuItems.FilledHeartGlyph : MenuItems.HeartGlyph }, toggle);
            string name = isFavourite ? "Remove from Favourites" : "Add to Favourites";
            AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
        }

        /// <summary>Shows the stars.</summary>
        public void AddRating(IRated item) => panel.ShowRating(item);

        /// <summary>Adds one of the other commands, in the list at the end.</summary>
        public Button Add(string text, string glyph, Action click) => panel.AddItem(text, new FontIcon { Glyph = glyph }, click);
    }
}
