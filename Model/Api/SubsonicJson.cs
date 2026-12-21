using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinSonic.Model.Api
{
    /// <summary>Reads JSON responses into the models generated from the OpenSubsonic contract (see Model/OpenApi).</summary>
    internal static class SubsonicJson
    {
        internal static readonly JsonSerializerOptions Options = new()
        {
            Converters = { new LenientStringConverter(), new LenientValueConverter() },
        };

        /// <exception cref="SubsonicApiException">The server reported an error.</exception>
        /// <exception cref="IllegalResponseException">The text isn't a Subsonic response.</exception>
        public static T ReadResponse<T>(string json) where T : SubsonicSuccessResponse
        {
            try
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("subsonic-response", out var response)
                    || response.ValueKind != JsonValueKind.Object)
                {
                    throw new IllegalResponseException();
                }
                // Subsonic reports errors with HTTP 200 and status="failed".
                if (response.TryGetProperty("status", out var status) && status.ValueEquals("failed"))
                {
                    var error = response.Deserialize<SubsonicFailureResponse>(Options)?.Error;
                    throw new SubsonicApiException(error?.Code ?? 0, error?.Message ?? "The server reported an error.", error?.HelpUrl);
                }
                var result = response.Deserialize<T>(Options) ?? throw new IllegalResponseException();
                ApiLog.UnreadableValues.SetSource(response.GetRawText);
                return result;
            }
            catch (JsonException ex)
            {
                throw new IllegalResponseException(ex);
            }
        }

        /// <summary>Some servers write text that looks like a number (an id, or the album "1989") as a JSON number.</summary>
        private sealed class LenientStringConverter : JsonConverter<string>
        {
            public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Number)
                {
                    using var number = JsonDocument.ParseValue(ref reader);
                    return number.RootElement.GetRawText();
                }
                if (reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                {
                    return reader.GetBoolean() ? "true" : "false";
                }
                return reader.GetString();
            }

            public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
        }
    }
}
