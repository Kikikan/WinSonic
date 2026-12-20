using System.Diagnostics;
using WinSonic.Persistence;

namespace WinSonic.Player
{
    /// <summary>
    /// A log of what the player does (states, positions, seeks, failures), for tracking down playback problems
    /// (LocalState\playback.log). It never contains URLs or credentials: stream URLs carry the login token.
    /// </summary>
    public static class PlaybackLog
    {
        private static readonly LogFile File = new("playback", 1024 * 1024);

        public static void Write(string message)
        {
            Debug.WriteLine(message);
            File.Write(message);
        }
    }
}
