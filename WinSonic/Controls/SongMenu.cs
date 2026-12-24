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
        public static ActionMenu Create(SongListViewModel list, Song song, Page page)
        {
            var menu = new ActionMenu();
            menu.AddMain("Play Now", PlayGlyph, () => list.PlayCommand.Execute(song));
            menu.AddMain("Play Next", PlayNextIcon(), () => list.PlayNextCommand.Execute(song));
            menu.AddMain("Add to Queue", AddToQueueIcon(), () => list.EnqueueCommand.Execute(song));
            menu.AddFavourite(song.IsFavourite, () => list.ToggleFavouriteCommand.Execute(song));
            menu.AddRating(song);
            menu.Add("Add to Playlist…", AddToPlaylistGlyph, async () =>
            {
                var (dialog, result) = AddToPlaylistDialog.CreateDialog(page, song);
                AddToPlaylistDialog.ProcessDialog(await dialog.ShowAsync(), result);
            });
            if (App.Current.Songs.IsDownloaded(song))
            {
                menu.Add("Remove Download", DeleteGlyph, () => App.Current.Songs.Remove([song]));
            }
            else
            {
                menu.Add("Download", DownloadGlyph, () => App.Current.Download([song]));
            }
            menu.AddShareItem(song, page);
            return menu;
        }
    }
}
