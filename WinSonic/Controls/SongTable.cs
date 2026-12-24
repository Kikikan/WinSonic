using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;
using System.Linq;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    /// <summary>
    /// Sets up a <see cref="GridTable"/> of songs the same way on every page: which song is playing, a heart to
    /// favourite a song, its rating and length, and keeping all of that up to date while the table is shown.
    /// </summary>
    public static class SongTable
    {
        public const string NowPlayingGlyph = "\uE995";
        private const string AverageHeader = "Average";
        private const string HeartGlyph = "\uEB51";
        private const string FilledHeartGlyph = "\uEB52";

        /// <summary>
        /// Shows <paramref name="list"/>'s songs in <paramref name="table"/> with <paramref name="columns"/>,
        /// between a now-playing marker and the rating, heart and length columns. The average rating has a column
        /// only while there are any.
        /// </summary>
        public static void Setup(GridTable table, SongListViewModel list, params GridTableColumn[] columns)
        {
            List<GridTableColumn> withAverage = [NowPlaying(), .. columns, Rating(), Average(), Favourite(list), Time()];
            List<GridTableColumn> withoutAverage = [.. withAverage.Where(c => c.Header != AverageHeader)];
            table.Columns = list.HasAverageRatings ? withAverage : withoutAverage;
            list.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SongListViewModel.HasAverageRatings))
                {
                    table.Columns = list.HasAverageRatings ? withAverage : withoutAverage;
                }
            };
            table.IsCurrent = item => IsPlaying((Song)item);

            list.SongChanged += (_, song) => table.Refresh(song);
            EventHandler<Song?> currentSongChanged = (_, _) => table.RefreshRows();
            EventHandler<FavouriteChange> favouriteChanged = (_, change) => list.Apply(change);
            EventHandler<RatingChange> ratingChanged = (_, change) => list.Apply(change);
            table.Loaded += (_, _) =>
            {
                // Loaded can come twice without Unloaded in between: never subscribe twice.
                App.Current.Player.CurrentSongChanged -= currentSongChanged;
                Favourites.Changed -= favouriteChanged;
                Ratings.Changed -= ratingChanged;
                App.Current.Player.CurrentSongChanged += currentSongChanged;
                Favourites.Changed += favouriteChanged;
                Ratings.Changed += ratingChanged;
                table.RefreshRows(); // A song may have started while the page was away.
            };
            table.Unloaded += (_, _) =>
            {
                App.Current.Player.CurrentSongChanged -= currentSongChanged;
                Favourites.Changed -= favouriteChanged;
                Ratings.Changed -= ratingChanged;
            };
        }

        /// <summary>The song playing now, even when this page loaded its own copy of it.</summary>
        public static bool IsPlaying(Song song) =>
            App.Current.Player.CurrentSong is Song current
            && current.Id == song.Id && current.Server.Address == song.Server.Address;

        private static GridTableColumn NowPlaying() =>
            GridTableColumn.For<Song>("", new GridLength(36, GridUnitType.Pixel), s => IsPlaying(s) ? NowPlayingGlyph : null)
                with { IsIcon = true, Sortable = false, Description = item => IsPlaying((Song)item) ? "Now playing" : null };

        private static GridTableColumn Rating() =>
            GridTableColumn.For<Song>("Rating", new GridLength(116, GridUnitType.Pixel), _ => null, s => s.Rating)
                with
                {
                    IsIcon = true,
                    CreateCell = () => new StarCell(),
                    Description = item => Ratings.Describe(((Song)item).Rating),
                };

        /// <summary>The average of all users' ratings, e.g. 4.3.</summary>
        private static GridTableColumn Average() =>
            GridTableColumn.For<Song>(AverageHeader, new GridLength(100, GridUnitType.Pixel),
                s => s.AverageRating?.ToString("0.0"), s => s.AverageRating)
                with { Description = item => ((Song)item).AverageRating is double average ? $"Average rating: {average:0.0} of 5" : null };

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
