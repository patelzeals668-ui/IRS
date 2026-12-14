using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PlantReport.Server.History;

/// <summary>Machine-wall-clock ordering only: offsets are preserved in payloads, never inferred for filtering.</summary>
public static partial class MachineClock
{
    private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];
    public const long Invalid = -1;

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|[+-][0-9]{2}:[0-9]{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex IsoTimestamp();

    public static DateTime? Parse(string? value, bool allowOffset = true)
    {
        if (value is null || value.Length > 33 || !IsoTimestamp().IsMatch(value)) return null;
        var split = value.IndexOfAny(['Z', '+', '-'], 19);
        if (split >= 0)
        {
            if (!allowOffset || !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _)) return null;
            value = value[..split];
        }
        return DateTime.TryParseExact(value, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
    }

    public static int Column(Profile profile) => Array.FindIndex(profile.Fields,
        f => string.Equals(f.Name, profile.Source.Timestamp, StringComparison.Ordinal) && f.Kind == "datetime");

    public static long IndexPayload(string json, int column)
    {
        if (column < 0) return Invalid;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var values = doc.RootElement;
            if (values.ValueKind != JsonValueKind.Array || column >= values.GetArrayLength()
                || values[column].ValueKind != JsonValueKind.String) return Invalid;
            return Parse(values[column].GetString())?.Ticks ?? Invalid;
        }
        catch (JsonException) { return Invalid; }
    }
}
