using System;
using System.Diagnostics;
using System.IO;
using Windows.Storage;

namespace WinSonic.Player
{
    /// <summary>
    /// A log of what the player does (states, positions, seeks, failures), for tracking down playback problems.
    /// It is kept in the app's local folder (LocalState\playback.log) and starts over when it reaches 1 MB.
    /// It never contains URLs or credentials: stream URLs carry the login token.
    /// </summary>
    public static class PlaybackLog
    {
        private const long MaxSize = 1024 * 1024;
        private static readonly object Lock = new();
        private static readonly string? FilePath = GetPath();

        private static string? GetPath()
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "playback.log");
            }
            catch (InvalidOperationException)
            {
                return null; // Not running as a packaged app.
            }
        }

        public static void Write(string message)
        {
            string line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
            Debug.WriteLine(line);
            if (FilePath == null)
            {
                return;
            }
            lock (Lock)
            {
                try
                {
                    if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxSize)
                    {
                        File.Delete(FilePath);
                    }
                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }
                catch (IOException)
                {
                    // Logging must never break playback.
                }
            }
        }
    }
}
