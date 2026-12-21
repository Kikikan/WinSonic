using System.Text.Json.Serialization;

namespace WinSonic.Model.Api
{
    /// <summary>What to play for a song. See <see cref="SubsonicApiHelper.GetStream"/>.</summary>
    /// <param name="Transcoded">The server converts it while sending, so it can't be sought.</param>
    /// <param name="Codec">The converted format, such as opus or mp3; null for the original.</param>
    /// <param name="Offset">Where in the song the stream begins.</param>
    /// <param name="CanStartAt">The server can begin a converted stream anywhere in the song.</param>
    public sealed record SongStream(Uri Uri, bool Transcoded, string? Codec, TimeSpan Offset, bool CanStartAt)
    {
        public static SongStream Original(Song song) => new(song.StreamUri, false, null, TimeSpan.Zero, true);
    }

    // The contract doesn't define this response as a class of its own, so it isn't among the generated ones.
    public class TranscodeDecisionSuccessResponse : SubsonicSuccessResponse
    {
        [JsonPropertyName("transcodeDecision")]
        public TranscodeDecision? TranscodeDecision { get; set; }
    }
}
