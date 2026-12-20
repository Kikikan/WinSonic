using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinSonic.Model.Api
{
    /// <summary>
    /// Reads numbers, dates and flags that servers write differently from the contract, such as a "played" date of ""
    /// for an album never played. A value that can't be understood counts as missing: without this, one odd field
    /// in one album would keep the whole page from loading.
    /// </summary>
    internal sealed class LenientValueConverter : JsonConverterFactory
    {
        private static readonly Dictionary<Type, Func<string, object?>> Parsers = new()
        {
            [typeof(int)] = text => ParseNumber(text) is double n && n is >= int.MinValue and <= int.MaxValue ? (int)n : null,
            [typeof(long)] = text => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n
                : ParseNumber(text) is double d && Math.Abs(d) < long.MaxValue ? (long)d : null,
            [typeof(double)] = text => ParseNumber(text),
            [typeof(float)] = text => ParseNumber(text) is double n ? (float)n : null,
            [typeof(bool)] = text => bool.TryParse(text, out bool flag) ? flag : text switch { "1" => true, "0" => false, _ => null },
            [typeof(DateTimeOffset)] = text => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null,
        };

        private static double? ParseNumber(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;

        public override bool CanConvert(Type type) => Parsers.ContainsKey(Nullable.GetUnderlyingType(type) ?? type);

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options)
        {
            var valueType = Nullable.GetUnderlyingType(type);
            return (JsonConverter)Activator.CreateInstance(valueType != null
                ? typeof(Optional<>).MakeGenericType(valueType)
                : typeof(Required<>).MakeGenericType(type))!;
        }

        private static T? Read<T>(ref Utf8JsonReader reader) where T : struct
        {
            long position = reader.TokenStartIndex;
            // Servers may send "" for a field they support but have no value for, so that isn't worth reporting.
            bool empty = reader.TokenType == JsonTokenType.String && reader.ValueSpan.IsEmpty && !reader.HasValueSequence;
            T? value = ReadValue<T>(ref reader);
            if (value == null && !empty)
            {
                ApiLog.UnreadableValues.Add(position, typeof(T));
            }
            return value;
        }

        private static T? ReadValue<T>(ref Utf8JsonReader reader) where T : struct
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    // Handles more fraction digits than DateTimeOffset.Parse; some servers send nanoseconds.
                    if (typeof(T) == typeof(DateTimeOffset) && reader.TryGetDateTimeOffset(out var date))
                    {
                        return (T)(object)date;
                    }
                    return (T?)Parsers[typeof(T)](reader.GetString()!);
                case JsonTokenType.Number:
                    using (var number = JsonDocument.ParseValue(ref reader))
                    {
                        // A bare number is no date, though parsing one as text could succeed.
                        return typeof(T) == typeof(DateTimeOffset) ? null : (T?)Parsers[typeof(T)](number.RootElement.GetRawText());
                    }
                case JsonTokenType.True or JsonTokenType.False:
                    return typeof(T) == typeof(bool) ? (T)(object)reader.GetBoolean() : null;
                default:
                    reader.Skip();
                    return null;
            }
        }

        /// <summary>An optional field: missing means null.</summary>
        private sealed class Optional<T> : JsonConverter<T?> where T : struct
        {
            public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Read<T>(ref reader);
            public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options) => throw new NotSupportedException();
        }

        /// <summary>A field the contract requires: missing means 0, false or the earliest date.</summary>
        private sealed class Required<T> : JsonConverter<T> where T : struct
        {
            public override bool HandleNull => true;
            public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Read<T>(ref reader) ?? default;
            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => throw new NotSupportedException();
        }
    }
}
