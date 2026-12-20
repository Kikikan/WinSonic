namespace WinSonic.Model.Settings
{
    public class LoggingSettingGroup : ISettingGroup<Dictionary<string, string>>
    {
        /// <summary>Whether log files are written. Off by default: they are only needed for tracking down a problem.</summary>
        public bool Enabled { get; set; }

        public string Key => "logging";

        public void Load(Dictionary<string, string> settings)
        {
            Enabled = settings.TryGetValue("enabled", out var enabled) && bool.TryParse(enabled, out bool value) && value;
        }

        public Dictionary<string, string> ToData()
        {
            return new Dictionary<string, string>
            {
                ["enabled"] = Enabled.ToString()
            };
        }
    }
}
