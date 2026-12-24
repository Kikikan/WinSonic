using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using WinSonic.Model.Api;

namespace WinSonic.Controls
{
    /// <summary>The content of an <see cref="ActionMenu"/>.</summary>
    public sealed partial class ActionMenuPanel : UserControl
    {
        public ActionMenuPanel()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                if (RatingPanel.Visibility == Visibility.Visible)
                {
                    // The stars are in the middle, so from most buttons the arrow keys would pass them by.
                    foreach (var button in MainPanel.Children)
                    {
                        button.XYFocusDown = Stars.FocusTarget;
                    }
                    if (ItemsPanel.Children.Count > 0)
                    {
                        ItemsPanel.Children[0].XYFocusUp = Stars.FocusTarget;
                    }
                }
            };
        }

        /// <summary>A command was chosen, so the menu should close.</summary>
        public event EventHandler? Chosen;

        public Button AddMain(string label, IconElement icon, Action click)
        {
            var content = new StackPanel { Spacing = 6 };
            content.Children.Add(new Viewbox { Child = icon, Width = 20, Height = 20 });
            content.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] });
            var button = CreateButton(label, content, "MainButtonStyle", click);
            MainPanel.Children.Add(button);
            return button;
        }

        public Button AddItem(string text, IconElement icon, Action click)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            content.Children.Add(new Viewbox { Child = icon, Width = 16, Height = 16 });
            content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var button = CreateButton(text, content, "ItemButtonStyle", click);
            ItemsPanel.Children.Add(button);
            return button;
        }

        public void ShowRating(IRated item)
        {
            Stars.Item = item;
            RatingPanel.Visibility = Visibility.Visible;
        }

        private Button CreateButton(string name, UIElement content, string style, Action click)
        {
            var button = new Button { Content = content, Style = (Style)Resources[style] };
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                Chosen?.Invoke(this, EventArgs.Empty); // First: the command may open a dialog.
                click();
            };
            return button;
        }

        private void Stars_Tapped(object sender, TappedRoutedEventArgs e) => Chosen?.Invoke(this, EventArgs.Empty);

        // Left and right change the rating. Up and down would too, but on the way through a menu nobody expects that.
        private void Stars_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            FocusNavigationDirection? direction = e.Key switch
            {
                Windows.System.VirtualKey.Up => FocusNavigationDirection.Up,
                Windows.System.VirtualKey.Down => FocusNavigationDirection.Down,
                _ => null,
            };
            if (direction is FocusNavigationDirection value)
            {
                FocusManager.TryMoveFocus(value, new FindNextElementOptions { SearchRoot = Content });
                e.Handled = true;
            }
        }
    }
}
