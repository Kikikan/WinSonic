using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinSonic.Model.Api;

namespace WinSonic.Model.Tests;

/// <summary>
/// Real servers stray from the OpenSubsonic contract in any field: one sent "played": "" for an album never
/// played, and the albums page failed to load. These go through every field of every generated model, so fields
/// of features added later, and of newer contracts, are covered too.
/// </summary>
public class ContractTests
{
    private static readonly string[] OddValues =
        ["\"\"", "null", "\"n/a\"", "0", "-1", "1.5", "99999999999999999999", "\"12\"", "true", "\"0000-00-00\"", "\"2024-01-02 03:04:05\""];

    public static TheoryData<string> Models()
    {
        var data = new TheoryData<string>();
        foreach (var type in typeof(SubsonicSuccessResponse).Assembly.GetTypes()
            .Where(t => t.IsClass && JsonProperties(t).Any()))
        {
            data.Add(type.Name);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void One_odd_value_does_not_make_the_response_unreadable(string model)
    {
        var type = typeof(SubsonicSuccessResponse).Assembly.GetType($"WinSonic.Model.Api.{model}")!;
        List<string> failures = [];
        foreach (var (name, property) in JsonProperties(type).Where(p => IsSingleValue(p.Property.PropertyType)))
        {
            foreach (string value in OddValues)
            {
                string json = $"{{\"{name}\":{value}}}";
                try
                {
                    JsonSerializer.Deserialize(json, type, SubsonicJson.Options);
                }
                catch (JsonException ex)
                {
                    failures.Add($"{json} ({property.PropertyType.Name}): {ex.Message}");
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static bool IsSingleValue(Type type) =>
        type == typeof(string) || (Nullable.GetUnderlyingType(type) ?? type).IsValueType;

    private static IEnumerable<(string Name, PropertyInfo Property)> JsonProperties(Type type) => type.GetProperties()
        .Select(p => (p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name, p))
        .Where(p => p.Name != null)!;
}
