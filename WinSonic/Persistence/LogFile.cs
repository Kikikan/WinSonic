using System;
using System.Diagnostics;
using System.IO;
using Windows.Storage;

namespace WinSonic.Persistence
{
    /// <summary>
    /// A log in the app's local folder (LocalState). When it reaches its size limit it starts over,
    /// keeping the last full one as name.previous.log.
    /// </summary>
    public sealed class LogFile(string name, long maxSize)
    {
        /// <summary>Whether anything is written. Off unless the user turns logging on in the settings.</summary>
        public static bool Enabled { get; set; }

        /// <summary>API calls with the server's responses, and unexpected errors (LocalState\app.log).</summary>
        public static LogFile App { get; } = new("app", 5 * 1024 * 1024);

        private readonly object _lock = new();
        private readonly string? _folder = GetFolder();

        private static string? GetFolder()
        {
            try
            {
                return ApplicationData.Current.LocalFolder.Path;
            }
            catch (InvalidOperationException)
            {
                return null; // Not running as a packaged app.
            }
        }

        public void Write(string message)
        {
            if (!Enabled || _folder == null)
            {
                return;
            }
            string path = Path.Combine(_folder, $"{name}.log");
            lock (_lock)
            {
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length > maxSize)
                    {
                        File.Move(path, Path.Combine(_folder, $"{name}.previous.log"), overwrite: true);
                    }
                    File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine($"Logging failed: {ex.Message}"); // Logging must never break the app.
                }
            }
        }
    }
}
