using System.ComponentModel;

namespace WinSonic.Model.Settings
{
    /// <summary>How the loudness of songs is evened out.</summary>
    public enum ReplayGainMode
    {
        [Description("Off")]
        Off,
        /// <summary>By album for a song next to another one from its album in the queue, otherwise by track.</summary>
        [Description("Auto")]
        Auto,
        /// <summary>Every song gets as loud as the others.</summary>
        [Description("Track")]
        Track,
        /// <summary>Every album gets as loud as the others; its quiet songs stay quieter than its loud ones.</summary>
        [Description("Album")]
        Album,
    }
}
