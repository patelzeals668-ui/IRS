using System.Globalization;
using System.Text.Json;
using PlantReport.Server.Explorer;

namespace PlantReport.Server.History;

public static class CaptureIntegrity
{
    public const int WindowSize = 100;
    public const int CursorBatchSize = 500;

    // A SQL restore or identity reset must never silently become an apparently
    // quiet source. Do not move the persisted checkpoint backwards automatically.
    public static void VerifyCheckpoint(Profile profile, long? checkpoint, string? latest)
    {
        if (profile.Cursor is null || checkpoint is null) return;
        if (latest is null)
            throw new ExplorerException(409,"Source is empty behind its saved checkpoint. Verify the database before resuming. Archive unchanged.");
        var index = Array.FindIndex(profile.Fields, f=>f.Name==profile.Cursor);
        using var parsed = JsonDocument.Parse(latest);
        var row = parsed.RootElement;
        if (index < 0 || row.ValueKind != JsonValueKind.Array || index >= row.GetArrayLength() ||
            !long.TryParse(row[index].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var newest))
            throw new ExplorerException(409,"Source checkpoint could not be verified. Check the source schema. Archive unchanged.");
        if (newest < checkpoint.Value)
            throw new ExplorerException(409,"Source identity is behind its saved checkpoint. Check for database restore or reseed. Archive unchanged.");
    }

    public static string PollMessage(Profile profile, Progress previous, List<string> rows)
    {
        if (profile.Cursor is not null)
            return rows.Count == CursorBatchSize ? "Catching up from the saved checkpoint" : "Connected · checkpoint mode";
        if (rows.Count != WindowSize) return "Connected · latest-window mode (completeness not guaranteed)";
        var old = JsonSerializer.Deserialize<string[]>(previous.Window) ?? [];
        return old.Length == WindowSize && !old.Intersect(rows,StringComparer.Ordinal).Any()
            ? "Connected · no overlap between full windows; records may have been missed"
            : "Connected · latest-window limit reached; records may have been missed";
    }
}
