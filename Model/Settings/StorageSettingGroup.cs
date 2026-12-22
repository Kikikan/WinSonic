namespace WinSonic.Model.Settings
{
    public class StorageSettingGroup : ISettingGroup<Dictionary<string, string>>
    {
        public const int DefaultCacheLimitMb = 1024;

        /// <summary>How much of the device played songs may take up, in MB; 0 keeps none.</summary>
        public int CacheLimitMb { get; set; } = DefaultCacheLimitMb;

        public long CacheLimitBytes => CacheLimitMb * 1024L * 1024;

        public string Key => "storage";

        public void Load(Dictionary<string, string> settings)
        {
            CacheLimitMb = settings.TryGetValue("cacheLimitMb", out var limit) && int.TryParse(limit, out int mb) && mb >= 0
                ? mb : DefaultCacheLimitMb;
        }

        public Dictionary<string, string> ToData()
        {
            return new Dictionary<string, string>
            {
                ["cacheLimitMb"] = CacheLimitMb.ToString()
            };
        }
    }
}
