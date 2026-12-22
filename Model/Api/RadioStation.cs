using System.Text.Json;

namespace WinSonic.Model.Api
{
    /// <summary>An internet radio station that a server lists.</summary>
    public class RadioStation : ApiObject
    {
        public string Name { get; private set; }
        /// <summary>The stream address as the server has it.</summary>
        public string StreamUrl { get; private set; }
        /// <summary>The home page as the server has it, or "".</summary>
        public string HomePageUrl { get; private set; }
        /// <summary>Null when the address isn't a web address: such a station can't be played.</summary>
        public Uri? StreamUri { get; private set; }
        public Uri? HomePageUri { get; private set; }
        public Uri? CoverImageUri { get; private set; }

        public RadioStation(InternetRadioStation station, Server server) : base(station.Id, server)
        {
            Name = station.Name;
            StreamUrl = station.StreamUrl;
            HomePageUrl = station.HomePageUrl ?? "";
            // Some servers spell it like the request parameter, with a small p.
            if (HomePageUrl.Length == 0 && station.AdditionalProperties.TryGetValue("homepageUrl", out var other)
                && other is JsonElement { ValueKind: JsonValueKind.String } text)
            {
                HomePageUrl = text.GetString() ?? "";
            }
            StreamUri = WebUri(StreamUrl);
            HomePageUri = WebUri(HomePageUrl);
            CoverImageUri = string.IsNullOrEmpty(station.CoverArt) ? null : server.BuildUri("getCoverArt", ("id", station.CoverArt));
        }

        /// <summary>
        /// The address if it is an http or https one, else null. Stations come from the server, and an address such as
        /// file: or a network share must not be opened.
        /// </summary>
        public static Uri? WebUri(string? text) =>
            Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? uri
                : null;

        public override string ToString() => Name;
    }
}
