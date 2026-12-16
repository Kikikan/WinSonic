using Microsoft.UI.Xaml.Controls;

namespace WinSonic.Controls
{
    /// <summary>The right-click menu of a song in the queue.</summary>
    public static class QueueSongCommandBarFlyout
    {
        /// <param name="index">The song's position in <see cref="Player.PlayerService.Queue"/>.</param>
        public static CommandBarFlyout Create(int index)
        {
            var flyout = new CommandBarFlyout { AlwaysExpanded = true };

            var playButton = new AppBarButton
            {
                Label = "Play",
                Icon = new FontIcon { Glyph = "\uE768" }
            };
            playButton.Click += (_, _) =>
            {
                App.Current.Player.PlayAt(index);
                flyout.Hide();
            };

            var removeButton = new AppBarButton
            {
                Label = "Remove",
                Icon = new FontIcon { Glyph = "\uE738" }
            };
            removeButton.Click += (_, _) =>
            {
                // The queue page refreshes itself from PlayerService.QueueChanged.
                App.Current.Player.Remove(index);
                flyout.Hide();
            };

            flyout.PrimaryCommands.Add(playButton);
            flyout.PrimaryCommands.Add(removeButton);

            return flyout;
        }
    }
}
