using WinSonic.Model;
using WinSonic.Model.Api;

namespace WinSonic.ViewModels;

/// <summary>What it takes to show and play a song without asking its server. Contains no login.</summary>
internal sealed record SavedSong(string Server, string Id, string Title, string Album, string Artist, string? ArtistId,
    string MainArtist, string? CoverArt, string? ContentType, int Disc, int Track, bool Favourite, int Duration, int BitRate)
{
    public static SavedSong From(Song song) => new(song.Server.CredentialKey, song.Id, song.Title, song.Album, song.Artist,
        song.ArtistId, song.MainArtist, song.CoverArtId, song.ContentType, song.DiskNumber, song.Track, song.IsFavourite,
        song.Duration, song.BitRate);

    public Song ToSong(Server server) => new(new Child
    {
        Id = Id,
        Title = Title,
        Album = Album,
        Artist = Artist,
        ArtistId = ArtistId,
        Artists = ArtistId == null ? null : [new ArtistID3 { Id = ArtistId, Name = MainArtist }],
        CoverArt = CoverArt,
        ContentType = ContentType,
        DiscNumber = Disc,
        Track = Track,
        Starred = Favourite ? DateTimeOffset.UnixEpoch : null,
        Duration = Duration,
        BitRate = BitRate,
    }, server);
}
