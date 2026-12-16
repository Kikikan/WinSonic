using Microsoft.UI.Xaml.Controls;
using System;
using WinSonic.Model.Api;
using WinSonic.Pages.Dialog;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    public class SongCommandBarFlyout
    {
        /// <summary>The right-click menu of a song in <paramref name="list"/>.</summary>
        public static CommandBarFlyout Create(SongListViewModel list, Song song, Page page)
        {
            var flyout = new CommandBarFlyout { AlwaysExpanded = true };

            var playNowButton = new AppBarButton
            {
                Label = "Play Now",
                Icon = new FontIcon { Glyph = "\uE768" }
            };
            playNowButton.Click += (sender, e) => { list.PlayCommand.Execute(song); flyout.Hide(); };

            var playNextButton = new AppBarButton
            {
                Label = "Play Next",
                Icon = new FontIcon { Glyph = "\uE893" }
            };
            playNextButton.Click += (sender, e) => { list.PlayNextCommand.Execute(song); flyout.Hide(); };

            var addToQueueButton = new AppBarButton
            {
                Label = "Add to Queue",
                Icon = new FontIcon { Glyph = "\uE710" }
            };
            addToQueueButton.Click += (sender, e) => { list.EnqueueCommand.Execute(song); flyout.Hide(); };

            var separator = new AppBarSeparator();

            var favouriteToggleButton = new AppBarToggleButton
            {
                Label = song.IsFavourite ? "Unfavourite" : "Favourite",
                IsChecked = song.IsFavourite,
                Icon = new FontIcon
                {
                    Glyph = song.IsFavourite ? "\uEA92" : "\uEB51"
                }
            };
            favouriteToggleButton.Click += async (sender, e) => { flyout.Hide(); await list.ToggleFavouriteCommand.ExecuteAsync(song); };

            var addToPlaylistButton = new AppBarButton
            {
                Label = "Add to Playlist",
                Icon = new FontIcon { Glyph = "\uEA37" }
            };
            addToPlaylistButton.Click += (sender, e) => AddToPlaylist(flyout, song, page);

            flyout.PrimaryCommands.Add(playNowButton);
            flyout.PrimaryCommands.Add(playNextButton);
            flyout.PrimaryCommands.Add(addToQueueButton);
            flyout.PrimaryCommands.Add(separator);
            flyout.PrimaryCommands.Add(favouriteToggleButton);
            flyout.PrimaryCommands.Add(addToPlaylistButton);

            return flyout;
        }

        private static async void AddToPlaylist(CommandBarFlyout flyout, Song song, Page page)
        {
            flyout.Hide();
            var result = AddToPlaylistDialog.CreateDialog(page, song);
            AddToPlaylistDialog.ProcessDialog(await result.Item1.ShowAsync(), result.Item2);
        }
    }
}
