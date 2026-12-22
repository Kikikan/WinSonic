namespace WinSonic.Model.Settings
{
    public class PlayerSettingGroup : ISettingGroup<Dictionary<string, string>>
    {
        public double Volume { get; set; } = 1;
        public ReplayGainMode ReplayGain { get; set; } = ReplayGainMode.Off;

        public string Key => "player";

        public PlayerSettingGroup() { }

        public void Load(Dictionary<string, string> settings)
        {
            Volume = double.Parse(settings["volume"]);
            // Not there in settings from before ReplayGain.
            ReplayGain = Enum.TryParse(settings.GetValueOrDefault("replayGain"), out ReplayGainMode mode) ? mode : ReplayGainMode.Off;
        }

        public Dictionary<string, string> ToData()
        {
            var d = new Dictionary<string, string>
            {
                ["volume"] = Volume.ToString(),
                ["replayGain"] = ReplayGain.ToString()
            };
            return d;
        }
    }
}
