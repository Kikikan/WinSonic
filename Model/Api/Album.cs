namespace WinSonic.Model.Api
{
    public class Album : ApiObject, IFavourite
    {
        public string Title { get; private set; }
        public string Artist { get; private set; }
        public Uri CoverImageUrl { get; private set; }
        public bool IsFavourite { get; set; }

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

        }

        public override string ToString()
        {
            return Title;
        }
    }
}
