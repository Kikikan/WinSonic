using Microsoft.UI.Xaml;
using WinSonic.Model.Api;
using WinSonic.Pages.Control;
using WinSonic.ViewModels;

namespace WinSonic.Controls
{
    /// <summary>The columns song tables share, so every page shows a song the same way.</summary>
    public static class SongColumns
    {
        public static GridTableColumn Title(double stars) =>
            GridTableColumn.For<Song>("Title", new GridLength(stars, GridUnitType.Star), s => s.Title);

        public static GridTableColumn Artist(double stars) =>
            GridTableColumn.For<Song>("Artist", new GridLength(stars, GridUnitType.Star), s => s.Artist);

        public static GridTableColumn Album(double stars) =>
            GridTableColumn.For<Song>("Album", new GridLength(stars, GridUnitType.Star), s => s.Album);

        public static GridTableColumn Time() =>
            GridTableColumn.For<Song>("Time", new GridLength(80, GridUnitType.Pixel),
                s => SongListViewModel.FormatDuration(s.Duration), s => s.Duration);

        /// <summary>Disc and track number, e.g. 1.05.</summary>
        public static GridTableColumn Track() =>
            GridTableColumn.For<Song>("Track", new GridLength(80, GridUnitType.Pixel),
                s => $"{s.DiskNumber}.{s.Track:D2}", s => (s.DiskNumber, s.Track));
    }
}
