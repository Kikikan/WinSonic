using Microsoft.UI.Xaml.Controls;
using System.Collections.Generic;
using static WinSonic.Controls.MenuItems;

namespace WinSonic.Controls
{
    /// <summary>The right-click menu of the selected songs in the queue.</summary>
    public static class QueueMenu
    {
        /// <param name="indices">The selected songs' positions in <see cref="Player.PlayerService.Queue"/>.</param>
        public static MenuFlyout Create(IReadOnlyList<int> indices)
        {
            var player = App.Current.Player;
            var menu = new MenuFlyout();
            if (indices.Count == 1)
            {
                menu.Items.Add(Item("Play", PlayGlyph, () => player.PlayAt(indices[0])));
            }
            // The queue page refreshes itself from PlayerService.QueueChanged.
            menu.Items.Add(Item(indices.Count == 1 ? "Remove" : $"Remove {indices.Count} Songs", RemoveGlyph, () => player.Remove(indices)));
            return menu;
        }
    }
}
