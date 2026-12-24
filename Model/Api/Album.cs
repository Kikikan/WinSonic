namespace WinSonic.Model.Api
{
    public class Album : ApiObject, IFavourite, IRated
    {
        public string Title { get; private set; }
        public string Artist { get; private set; }
        public Uri CoverImageUrl { get; private set; }
        public bool IsFavourite { get; set; }
        public int Rating { get; set; }
        /// <summary>How often it was played, or null if the server didn't say.</summary>
        public int? PlayCount { get; init; }
        /// <summary>When it was last played, or null if never or the server didn't say.</summary>
        public DateTimeOffset? Played { get; init; }
        /// <summary>When it was added to the library, or null if the server didn't say.</summary>
        public DateTimeOffset? Created { get; init; }

        public SubsonicApiHelper.StarType Type => SubsonicApiHelper.StarType.Album;

        public Album(string id, string title, string artist, bool isFavourite, Server server) : base(id, server)
        {
            Title = title;
            Artist = artist;
            IsFavourite = isFavourite;
            CoverImageUrl = server.BuildUri("getCoverArt", ("id", id));
        }

        public Album(AlbumID3 album, Server server) : this(album.Id, album.Name, album.Artist ?? "", album.Starred != null, server)
        {
            Rating = Math.Clamp(album.UserRating ?? 0, 0, 5);
            PlayCount = album.PlayCount;
            Played = album.Played;
            // Required by the contract, so a missing one is read as the earliest date.
            Created = album.Created == default ? null : album.Created;
        }

        /// <summary>The cover scaled by the server to fit <paramref name="size"/> pixels, for places that show many.</summary>
        public Uri GetCoverUri(int size) => Server.BuildUri("getCoverArt", ("id", Id), ("size", size.ToString()));

        public override string ToString()
        {
            return Title;
        }
    }
}
