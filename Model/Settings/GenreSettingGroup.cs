namespace WinSonic.Model.Settings
{
    public class GenreSettingGroup : ISettingGroup<Dictionary<string, string>>
    {
        public enum GenreOrder
        {
            Name, MostSongs, MostAlbums
        }

        public GenreOrder OrderBy { get; set; } = GenreOrder.Name;

        public string Key => "genre";

        public void Load(Dictionary<string, string> settings)
        {
            OrderBy = (GenreOrder)int.Parse(settings["orderBy"]);
        }

        public Dictionary<string, string> ToData()
        {
            return new Dictionary<string, string>
            {
                ["orderBy"] = ((int)OrderBy).ToString()
            };
        }
    }
}
