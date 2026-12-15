using System.Text.Json.Serialization;

namespace PlantReport.Server.Reports;

[JsonConverter(typeof(JsonStringEnumConverter<ReportKind>))]
public enum ReportKind { AuditTrail, Alarms, DataLog }

public sealed record ReportRequest
{
    public string? ConnectionId { get; init; }
    public required string Database { get; init; }
    public ReportKind Kind { get; init; }
    /// <summary>Required for DataLog; optional override for the other kinds.</summary>
    public string? Table { get; init; }
    public string? TimeColumn { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string? User { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 100;
    public bool Ascending { get; init; }
}

public sealed record ReportColumn(string Name, string Title, string Type);

public sealed record ReportSummary(string Title, IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows);

public sealed record ReportResult(
    string Title,
    string Database,
    string Table,
    string? TimeColumn,
    string? UserColumn,
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<object?[]> Rows,
    long Total,
    int Page,
    int PageSize,
    ReportSummary? Summary)
{
    public IReadOnlyList<string>? SortColumns { get; init; }
    public long? InvalidMachineTimestampsInArchive { get; init; }
}

public sealed record ExportContext(
    ReportRequest Request,
    ReportResult Result,
    string SiteName,
    string GeneratedBy,
    DateTime GeneratedAt,
    bool Trial,
    string AppVersion,
    string? WindowsDesktopOperator = null,
    string WindowsServiceAccount = "NT SERVICE\\PlantReport")
{
    public bool Truncated => Result.Total > Result.Rows.Count;
    public string? FilterDescription { get; init; }

    public string PeriodText => (Request.From, Request.To) switch
    {
        (null, null) => "All records",
        ({ } f, null) => $"From {f:yyyy-MM-dd HH:mm}",
        (null, { } t) => $"Until {t:yyyy-MM-dd HH:mm}",
        ({ } f, { } t) => $"{f:yyyy-MM-dd HH:mm} to {t:yyyy-MM-dd HH:mm}",
    };

    public string FiltersText
    {
        get
        {
            if (FilterDescription is { } description) return description;
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Request.User)) parts.Add($"User = {Request.User}");
            if (!string.IsNullOrWhiteSpace(Request.Search)) parts.Add($"Text contains \"{Request.Search}\"");
            return parts.Count > 0 ? string.Join("; ", parts) : "None";
        }
    }
}
