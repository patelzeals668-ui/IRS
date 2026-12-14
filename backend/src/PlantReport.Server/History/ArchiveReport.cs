using System.Text.Json;
using PlantReport.Server.Explorer;
using PlantReport.Server.Reports;

namespace PlantReport.Server.History;

public sealed record ArchiveExportRequest(string Format, DateTimeOffset From, DateTimeOffset To, string[] Columns);

public static class ArchiveReport
{
    public static ReportResult Build(Archive archive, Profile profile, ArchiveExportRequest request, bool preview = false)
    {
        if (request.Format is not ("pdf" or "xlsx"))
            throw new ExplorerException(400,"Choose PDF or Excel.");
        if (request.From >= request.To || request.To-request.From > TimeSpan.FromDays(31))
            throw new ExplorerException(400,"Select a valid archive observation period of at most 31 days.");
        var maxColumns = request.Format=="pdf" ? 12 : 64;
        if (request.Columns is null || request.Columns.Length==0 || request.Columns.Length>maxColumns ||
            request.Columns.Distinct(StringComparer.Ordinal).Count()!=request.Columns.Length)
            throw new ExplorerException(400,$"Select between 1 and {maxColumns} unique source columns.");
        var indexes = request.Columns.Select(name=>Array.FindIndex(profile.Fields,f=>f.Name==name)).ToArray();
        if (indexes.Any(i=>i<0)) throw new ExplorerException(400,"An export column is not in this archive.");
        var limit = preview ? 50 : Math.Min(request.Format=="pdf"? 5_000:20_000, 200_000/(indexes.Length+1));
        var samples = archive.ExportRange(profile.Id,request.From,request.To,limit,preview);
        var columns = new List<ReportColumn> {new("__archive_utc","Archived UTC","text")};
        columns.AddRange(indexes.Select(i=>new ReportColumn(profile.Fields[i].Name,profile.Fields[i].Name,
            profile.Fields[i].Kind=="datetime" ? "text":profile.Fields[i].Kind)));
        var rows = new List<object?[]>();
        foreach (var sample in samples)
        {
            using var parsed = JsonDocument.Parse(sample.Payload);
            var values = parsed.RootElement;
            if (values.ValueKind!=JsonValueKind.Array || values.GetArrayLength()!=profile.Fields.Length)
                throw new ExplorerException(409,"An archived record has an incompatible schema. Export stopped; data was not changed.");
            var row = new object?[indexes.Length+1];
            row[0]=sample.Observed;
            for(var i=0;i<indexes.Length;i++) row[i+1]=Value(values[indexes[i]]);
            rows.Add(row);
        }
        return new ReportResult("Archived machine records",profile.Source.Database,
            profile.Source.Schema+"."+profile.Source.Table,"__archive_utc",null,columns,rows,rows.Count,1,rows.Count,null);
    }

    private static object? Value(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number when value.TryGetInt64(out var n) => n,
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.String => value.GetString(),
        _ => value.GetRawText()
    };
}
