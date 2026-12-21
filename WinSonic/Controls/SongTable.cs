using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    /// <summary>
    /// Sets up a <see cref="GridTable"/> of songs the same way on every page: which song is playing, a heart to
    /// favourite a song, its length, and keeping all of that up to date while the table is shown.
    /// </summary>
    public static class SongTable
    {
        public const string NowPlayingGlyph = "\uE995";
        private const string HeartGlyph = "\uEB51";
        private const string FilledHeartGlyph = "\uEB52";

        /// <summary>
        /// Shows <paramref name="list"/>'s songs in <paramref name="table"/> with <paramref name="columns"/>,
        /// between a now-playing marker and the heart and length columns.
        /// </summary>
        public static void Setup(GridTable table, SongListViewModel list, params GridTableColumn[] columns)
        {
            List<GridTableColumn> all = [NowPlaying(), .. columns, Favourite(list), Time()];
            table.Columns = all;
            table.IsCurrent = item => IsPlaying((Song)item);

            list.SongChanged += (_, song) => table.Refresh(song);
            EventHandler<Song?> currentSongChanged = (_, _) => table.RefreshRows();
            EventHandler<FavouriteChange> favouriteChanged = (_, change) => list.Apply(change);
            table.Loaded += (_, _) =>
            {
                // Loaded can come twice without Unloaded in between: never subscribe twice.
                App.Current.Player.CurrentSongChanged -= currentSongChanged;
                Favourites.Changed -= favouriteChanged;
                App.Current.Player.CurrentSongChanged += currentSongChanged;
                Favourites.Changed += favouriteChanged;
                table.RefreshRows(); // A song may have started while the page was away.
            };
            table.Unloaded += (_, _) =>
            {
                App.Current.Player.CurrentSongChanged -= currentSongChanged;
                Favourites.Changed -= favouriteChanged;
            };
        }

        /// <summary>The song playing now, even when this page loaded its own copy of it.</summary>
        public static bool IsPlaying(Song song) =>
            App.Current.Player.CurrentSong is Song current
            && current.Id == song.Id && current.Server.Address == song.Server.Address;

        private static GridTableColumn NowPlaying() =>
            GridTableColumn.For<Song>("", new GridLength(36, GridUnitType.Pixel), s => IsPlaying(s) ? NowPlayingGlyph : null)
                with { IsIcon = true, Sortable = false, Description = item => IsPlaying((Song)item) ? "Now playing" : null };

        private static GridTableColumn Favourite(SongListViewModel list) =>
            GridTableColumn.For<Song>("", new GridLength(40, GridUnitType.Pixel), s => s.IsFavourite ? FilledHeartGlyph : HeartGlyph)
                with
                {
                    IsIcon = true,
                    Sortable = false,
                    Dimmed = item => !((Song)item).IsFavourite,
                    Description = item => ((Song)item).IsFavourite ? "Favourite" : null,
                    Click = item => list.ToggleFavouriteCommand.Execute((Song)item),
                };

        public static GridTableColumn Title(double stars) =>
            GridTableColumn.For<Song>("Title", new GridLength(stars, GridUnitType.Star), s => s.Title);

        public static GridTableColumn Artist(double stars) =>
            GridTableColumn.For<Song>("Artist", new GridLength(stars, GridUnitType.Star), s => s.Artist);

        public static GridTableColumn Album(double stars) =>
            GridTableColumn.For<Song>("Album", new GridLength(stars, GridUnitType.Star), s => s.Album);

        private static GridTableColumn Time() =>
            GridTableColumn.For<Song>("Time", new GridLength(80, GridUnitType.Pixel),
                s => SongListViewModel.FormatDuration(s.Duration), s => s.Duration);

        /// <summary>Disc and track number, e.g. 1.05.</summary>
        public static GridTableColumn Track() =>
            GridTableColumn.For<Song>("Track", new GridLength(80, GridUnitType.Pixel),
                s => $"{s.DiskNumber}.{s.Track:D2}", s => (s.DiskNumber, s.Track));
    }
}
