using System;

namespace WinSonic.Player
{
    /// <summary>What is shown as playing: a song, or a radio station and its current track.</summary>
    public sealed record NowPlayingInfo(string Title, string Subtitle, string Album, Uri? Cover);
}
