using System.Text.Json;
using PlantReport.Server.Explorer;
using PlantReport.Server.Reports;

namespace PlantReport.Server.History;

public sealed record ArchiveExportRequest(string Format, DateTimeOffset? From, DateTimeOffset? To, string[] Columns,
    string? Clock = null, string? MachineFrom = null, string? MachineTo = null);

public readonly record struct ArchiveReportRange(bool Machine, DateTime From, DateTime To);


public static class ArchiveReport
{
    public static ArchiveReportRange Range(ArchiveExportRequest request)
    {
        ArchiveReportRange range;
        if (request.Clock == "machine")
        {
            var start = MachineClock.Parse(request.MachineFrom, allowOffset:false);
            var end = MachineClock.Parse(request.MachineTo, allowOffset:false);
            if (start is null || end is null || request.From is not null || request.To is not null)
                throw new ExplorerException(400,"Enter a Machine time date range without a timezone offset.");
            range = new(true,start.Value,end.Value);
        }
        else if ((request.Clock is null or "archive") && request.From is {} from && request.To is {} to &&
                 request.MachineFrom is null && request.MachineTo is null)
            range = new(false,from.UtcDateTime,to.UtcDateTime);
        else
            throw new ExplorerException(400,"Choose either a Machine time range or an Archived time range.");
        if (range.From >= range.To || range.To-range.From > TimeSpan.FromDays(31))
            throw new ExplorerException(400,"Select a valid period of at most 31 days.");
        return range;
    }

    public static ReportResult Build(Archive archive, Profile profile, ArchiveExportRequest request, bool preview = false,
        CancellationToken cancellationToken = default)
    {
        if (request.Format is not ("pdf" or "xlsx"))
            throw new ExplorerException(400,"Choose PDF or Excel.");
        var range = Range(request);
        if (range.Machine && MachineClock.Column(profile)<0)
            throw new ExplorerException(400,"This archive has no valid machine timestamp column. Choose Archived time.");
        var maxColumns = request.Format=="pdf" ? 12 : 64;
        if (request.Columns is null || request.Columns.Length==0 || request.Columns.Length>maxColumns ||
            request.Columns.Distinct(StringComparer.Ordinal).Count()!=request.Columns.Length)
            throw new ExplorerException(400,$"Select between 1 and {maxColumns} unique source columns.");
        var indexes = request.Columns.Select(name=>Array.FindIndex(profile.Fields,f=>f.Name==name)).ToList();
        if (indexes.Any(i=>i<0)) throw new ExplorerException(400,"An export column is not in this archive.");
        var timeIndex = MachineClock.Column(profile);
        // Preserve the machine clock in new reports even when a user deselects it as a data column.
        if (request.Clock is not null && timeIndex>=0 && !indexes.Contains(timeIndex)) indexes.Insert(0,timeIndex);
        var limit = preview ? 50 : Math.Min(request.Format=="pdf"? 5_000:20_000, 200_000/(indexes.Count+1));
        long? invalid = null;
        List<Sample> samples;
        if (range.Machine)
        {
            var indexed = archive.ExportMachineRange(profile,range.From,range.To,limit,preview,cancellationToken);
            samples = indexed.Rows;
            invalid = indexed.Invalid;
        }
        else samples = archive.ExportRange(profile.Id,request.From!.Value,request.To!.Value,limit,preview);
        var columns = new List<ReportColumn> {new("__archive_utc","Archived UTC","text")};
        columns.AddRange(indexes.Select(i=>new ReportColumn(profile.Fields[i].Name,request.Clock is not null && i==timeIndex ? $"Machine time ({profile.Fields[i].Name})" : profile.Fields[i].Name,
            profile.Fields[i].Kind=="datetime" ? "text":profile.Fields[i].Kind)));
        var rows = new List<object?[]>();
        foreach (var sample in samples)
        {
            using var parsed = JsonDocument.Parse(sample.Payload);
            var values = parsed.RootElement;
            if (values.ValueKind!=JsonValueKind.Array || values.GetArrayLength()!=profile.Fields.Length)
                throw new ExplorerException(409,"An archived record has an incompatible schema. Export stopped; data was not changed.");
            var row = new object?[indexes.Count+1];
            row[0]=sample.Observed;
            for(var i=0;i<indexes.Count;i++) row[i+1]=Value(values[indexes[i]]);
            rows.Add(row);
        }
        return new ReportResult("Archived machine records",profile.Source.Database,
            profile.Source.Schema+"."+profile.Source.Table,range.Machine ? profile.Source.Timestamp : "__archive_utc",
            null,columns,rows,rows.Count,1,rows.Count,null) { InvalidMachineTimestampsInArchive = invalid };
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
