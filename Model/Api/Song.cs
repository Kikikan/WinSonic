namespace WinSonic.Model.Api
{
    public class Song : ApiObject, IFavourite, IRated
    {
        public string Title { get; private set; }
        public string Album { get; private set; }
        /// <summary>The id of <see cref="Album"/>, or null if the server didn't say.</summary>
        public string? AlbumId { get; private set; }
        public string Artist { get; private set; }
        /// <summary>The id of <see cref="Artist"/>, or null if the server didn't say.</summary>
        public string? ArtistId { get; private set; }
        /// <summary>The one artist <see cref="ArtistId"/> stands for; <see cref="Artist"/> may name several, as in "A feat. B".</summary>
        public string MainArtist { get; private set; }
        /// <summary>What to ask the server for as the cover, or null if it has none.</summary>
        public string? CoverArtId { get; private set; }
        public Uri CoverImageUri { get; private set; }
        /// <summary>The original file. To respect the server's bitrate limit, ask <see cref="SubsonicApiHelper.GetStream"/>.</summary>
        public Uri StreamUri { get; private set; }
        /// <summary>MIME type of the original file. <see cref="StreamUri"/> requests format=raw, so this is what it sends.</summary>
        public string? ContentType { get; private set; }
        public int DiskNumber { get; private set; }
        public int Track { get; private set; }
        /// <summary>The year it came out, or null if the server didn't say.</summary>
        public int? Year { get; private set; }
        public bool IsFavourite { get; set; }
        public int Rating { get; set; }
        /// <summary>The average of all users' ratings, 1 to 5, or null if there are none or the server didn't say.</summary>
        public double? AverageRating { get; private set; }
        public int Duration { get; private set; }
        /// <summary>Bitrate of the original file in kbps, or 0 if the server didn't say.</summary>
        public int BitRate { get; private set; }
        /// <summary>ReplayGain in dB to make this song as loud as others, or null if the server didn't say.</summary>
        public double? TrackGain { get; private set; }
        /// <summary>ReplayGain in dB to make its album as loud as others, or null if the server didn't say.</summary>
        public double? AlbumGain { get; private set; }
        /// <summary>What the server suggests in dB for songs without the other two, or null.</summary>
        public double? FallbackGain { get; private set; }
        public SubsonicApiHelper.StarType Type => SubsonicApiHelper.StarType.Song;

        public Song(Child child, Server server) : base(child.Id, server)
        {
            Title = child.Title;
            Album = child.Album ?? "";
            AlbumId = child.AlbumId;
            Artist = child.Artist ?? "";
            ArtistId = child.ArtistId;
            MainArtist = child.Artists?.FirstOrDefault(a => a.Id == ArtistId)?.Name ?? Artist;
            DiskNumber = child.DiscNumber ?? 0;
            Track = child.Track ?? 0;
            Year = child.Year;
            IsFavourite = child.Starred != null;
            Rating = Math.Clamp(child.UserRating ?? 0, 0, 5);
            AverageRating = child.AverageRating > 0 ? child.AverageRating : null;
            Duration = child.Duration ?? 0;
            ContentType = child.ContentType;
            BitRate = child.BitRate ?? 0;
            // Its base gain is left out: that is part of the file, and decoders apply it.
            TrackGain = child.ReplayGain?.TrackGain;
            AlbumGain = child.ReplayGain?.AlbumGain;
            FallbackGain = child.ReplayGain?.FallbackGain;
            CoverArtId = child.CoverArt;
            CoverImageUri = server.BuildUri("getCoverArt", ("id", child.CoverArt));
            StreamUri = server.BuildUri("stream", ("id", Id), ("format", "raw"), ("estimateContentLength", "true"));
        }

        public override string ToString()
        {
            return Title;
        }
    }
}
