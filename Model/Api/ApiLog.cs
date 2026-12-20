using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace WinSonic.Model.Api
{
    /// <summary>
    /// Describes API calls for a log: what was asked, what the server answered, and which values in the answer
    /// couldn't be understood. This shows whether a problem is the server's or the app's.
    /// Login parameters are never included.
    /// </summary>
    public static partial class ApiLog
    {
        private const int ResponseStart = 4_000;
        private const int ProblemResponse = 100_000;

        /// <summary>Where entries go. Nothing is logged while this is null.</summary>
        public static Action<string>? Write { get; set; }

        /// <summary>Logs one API call, including its failure, and returns what <paramref name="read"/> made of the response.</summary>
        internal static async Task<T> Call<T>(string request, Func<Task<HttpResponseMessage>> send, Func<string, T> read)
        {
            var time = Stopwatch.StartNew();
            request = Shorten(LoginParameters().Replace(request, "$1=***"), ResponseStart);
            string? body = null;
            string status = "no response";
            try
            {
                using var response = await send();
                status = $"HTTP {(int)response.StatusCode}";
                body = await response.Content.ReadAsStringAsync();
                status += $", {body.Length} characters in {time.ElapsedMilliseconds} ms";
                response.EnsureSuccessStatusCode();
                UnreadableValues.Start();
                T result = read(body);
                Write?.Invoke($"{request} → {status}{UnreadableValues.Describe()}\n{Shorten(body, ResponseStart)}");
                return result;
            }
            catch (Exception ex)
            {
                Write?.Invoke($"{request} → {status}, FAILED after {time.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}"
                    + (ex.InnerException == null ? "" : $" ({ex.InnerException.Message})")
                    + (body == null ? "" : $"\n{Shorten(body, ProblemResponse)}"));
                throw;
            }
        }

        private static string Shorten(string text, int length) =>
            text.Length <= length ? text : $"{text[..length]}… ({text.Length - length} more characters)";

        [GeneratedRegex(@"(?<=[?&])(u|p|t|s|apiKey)=[^&]*")]
        private static partial Regex LoginParameters();

        /// <summary>Values in the response being read that had to be treated as missing.</summary>
        internal static partial class UnreadableValues
        {
            // Reading a response is synchronous, so it stays on one thread.
            [ThreadStatic] private static List<(long Position, Type Expected)>? _values;
            [ThreadStatic] private static string? _json;

            public static void Start()
            {
                _values = [];
                _json = null;
            }

            public static void Add(long position, Type expected) => _values?.Add((position, expected));

            /// <summary>Remembers the text that positions refer to.</summary>
            public static void SetSource(Func<string> json)
            {
                if (_values?.Count > 0)
                {
                    _json = json();
                }
            }

            /// <summary>One line per field, e.g. played: 12 unreadable, expected DateTimeOffset, first in …"played":""…</summary>
            public static string Describe()
            {
                if (_values is not { Count: > 0 } values || _json == null)
                {
                    return "";
                }
                byte[] json = Encoding.UTF8.GetBytes(_json);
                string Text(long from, long to) => Encoding.UTF8.GetString(json[(int)Math.Max(0, from)..(int)Math.Min(json.Length, to)]);
                var fields = values
                    .GroupBy(v => (Name: FieldName().Match(Text(v.Position - 100, v.Position)).Groups[1].Value, v.Expected))
                    .Select(g => $"\n  UNREADABLE {g.Key.Name}: {g.Count()} values, expected {g.Key.Expected.Name}, " +
                        $"first in …{Text(g.First().Position - 150, g.First().Position + 50)}…");
                return string.Concat(fields);
            }

            [GeneratedRegex(@"""([^""]*)""\s*:\s*$")]
            private static partial Regex FieldName();
        }
    }
}
