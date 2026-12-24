using Microsoft.UI.Xaml.Controls;
using System;
using WinSonic.Model.Api;
using WinSonic.Pages.Dialog;
using WinSonic.ViewModels;
using static WinSonic.Controls.MenuItems;

namespace WinSonic.Controls
{
    /// <summary>The right-click menu of a song in a song list.</summary>
    public static class SongMenu
    {
        public static MenuFlyout Create(SongListViewModel list, Song song, Page page)
        {
            var menu = new MenuFlyout();
            menu.Items.Add(Item("Play Now", PlayGlyph, () => list.PlayCommand.Execute(song)));
            menu.Items.Add(Item("Play Next", PlayNextGlyph, () => list.PlayNextCommand.Execute(song)));
            menu.Items.Add(Item("Add to Queue", AddToQueueGlyph, () => list.EnqueueCommand.Execute(song)));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(song.IsFavourite
                ? Item("Remove from Favourites", FilledHeartGlyph, () => list.ToggleFavouriteCommand.Execute(song))
                : Item("Add to Favourites", HeartGlyph, () => list.ToggleFavouriteCommand.Execute(song)));
            menu.Items.Add(Item("Add to Playlist…", AddToPlaylistGlyph, async () =>
            {
                var (dialog, result) = AddToPlaylistDialog.CreateDialog(page, song);
                AddToPlaylistDialog.ProcessDialog(await dialog.ShowAsync(), result);
            }));
            menu.Items.Add(App.Current.Songs.IsDownloaded(song)
                ? Item("Remove Download", DeleteGlyph, () => App.Current.Songs.Remove([song]))
                : Item("Download", DownloadGlyph, () => App.Current.Download([song])));
            menu.AddShareItem(song, page);
            return menu;
        }
    }
}
