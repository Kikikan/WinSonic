using System;
using WinSonic.Model.Api;
using WinSonic.Pages;
using WinSonic.ViewModels;

namespace WinSonic.ViewModel
{
    /// <summary>An album in one of the home page's lists.</summary>
    /// <param name="Detail">What the list is about, such as "12 plays", or "".</param>
    /// <param name="Stars">The rating as star glyphs in the list of the highest rated albums, or "".</param>
    public sealed record AlbumTile(Album Album, string Detail, string Stars = "")
    {
        // The album's page shows the same image, 300 high. This is enough for it at 150% scaling.
        private const int CoverSize = 450;

        public string Title => Album.Title;
        public string Artist => Album.Artist;

        /// <summary>What screen readers call it.</summary>
        public string Name => Stars.Length > 0 ? $"{Title}, {Artist}, {Detail}" : $"{Title}, {Artist}";

        /// <summary>For the album's page and menu, and for the full list, which shows the same image.</summary>
        public InfoWithPicture Picture { get; } =
            new(Album, Album.CoverImageUrl, Album.Title, Album.Artist, Album.IsFavourite, typeof(AlbumDetailPage), "")
            {
                ListImage = InfoWithPicture.CreateImage(Album.GetCoverUri(CoverSize)),
            };

        public override string ToString() => Name;

        public static AlbumTile Create(Album album, SubsonicApiHelper.AlbumListType list) => new(album, list switch
        {
            SubsonicApiHelper.AlbumListType.frequent when album.PlayCount is int plays => plays == 1 ? "1 play" : $"{plays:N0} plays",
            SubsonicApiHelper.AlbumListType.highest => Ratings.Describe(album.Rating) ?? "",
            SubsonicApiHelper.AlbumListType.recent when album.Played is DateTimeOffset played => DescribeDay(played.ToLocalTime().Date),
            _ => "",
        }, list == SubsonicApiHelper.AlbumListType.highest ? new string('\uE735', album.Rating) : "");

        private static string DescribeDay(DateTime day)
        {
            var today = DateTime.Today;
            return day >= today ? "Today"
                : day == today.AddDays(-1) ? "Yesterday"
                : day.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy");
        }
    }
}
