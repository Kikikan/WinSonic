using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinSonic.Model.Api;
using WinSonic.Pages.Dialog;
using WinSonic.ViewModel;
using WinSonic.ViewModels;
using static WinSonic.Controls.MenuItems;

namespace WinSonic.Controls
{
    /// <summary>The right-click menu of an album or artist, and the actions it shares with their pages' command bars.</summary>
    public static class SongCollectionMenu
    {
        /// <param name="songs">Loads the songs. Called only when a command needs them, so the menu opens at once.</param>
        public static ActionMenu Create(IFavourite obj, ApiObject apiObj, Func<Task<List<Song>>> songs, Page page, InfoWithPicture picture)
        {
            var menu = new ActionMenu();
            menu.AddMain("Play Now", PlayGlyph, async () => PlayNow(await songs()));
            menu.AddMain("Play Next", PlayNextIcon(), async () => PlayNext(await songs()));
            menu.AddMain("Add to Queue", AddToQueueIcon(), async () => AddToQueue(await songs()));
            menu.AddFavourite(obj.IsFavourite, () => Favourite(obj, apiObj, picture));
            if (obj is IRated rated)
            {
                menu.AddRating(rated);
            }
            menu.Add("Add to Playlist…", AddToPlaylistGlyph, async () => await AddToPlaylist(await songs(), page));
            menu.Add("Download", DownloadGlyph, async () => Download(await songs(), obj, apiObj));
            if (obj is Album) // The API can't share artists.
            {
                menu.AddShareItem(apiObj, page);
            }
            return menu;
        }

        /// <summary>The right-click menu of a genre.</summary>
        public static ActionMenu Create(MusicGenre genre)
        {
            var menu = new ActionMenu();
            menu.AddMain("Play Now", PlayGlyph, async () => PlayNow(await genre.GetSongs()));
            menu.AddMain("Shuffle Play", ShuffleGlyph, async () => ShufflePlay(await genre.GetSongs()));
            menu.AddMain("Play Next", PlayNextIcon(), async () => PlayNext(await genre.GetSongs()));
            menu.AddMain("Add to Queue", AddToQueueIcon(), async () => AddToQueue(await genre.GetSongs()));
            menu.Add("Download", DownloadGlyph, async () => App.Current.Download(await genre.GetSongs()));
            return menu;
        }

        /// <summary>Plays the songs in random order.</summary>
        public static void ShufflePlay(List<Song> songs) => PlayNow([.. songs.OrderBy(_ => Random.Shared.Next())]);

        public static void PlayNow(List<Song> songs) => App.Current.Player.PlayNow(songs);

        public static void PlayNext(List<Song> songs) => App.Current.Player.PlayNext(songs);

        public static void AddToQueue(List<Song> songs) => App.Current.Player.Enqueue(songs);

        /// <summary>Downloads an album's or artist's songs. The downloads page then lists the album as a whole.</summary>
        public static void Download(List<Song> songs, IFavourite? obj, ApiObject? apiObj) => App.Current.Download(songs,
            obj is Album album && apiObj != null ? new SongCollection(apiObj.Id, album.Title, IsPlaylist: false) : null);

        private static async void Favourite(IFavourite obj, ApiObject apiObj, InfoWithPicture picture)
        {
            bool success = await SubsonicApiHelper.Star(apiObj.Server, !obj.IsFavourite, obj.Type, apiObj.Id);
            if (success)
            {
                obj.IsFavourite = !obj.IsFavourite;
                picture.IsFavourite = !picture.IsFavourite;
            }
        }

        public static async Task AddToPlaylist(List<Song> songs, Page page)
        {
            var (dialog, result) = AddToPlaylistDialog.CreateDialog(page, songs);
            AddToPlaylistDialog.ProcessDialog(await dialog.ShowAsync(), result);
        }
    }
}
