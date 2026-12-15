using PlantReport.Server.Source;

namespace PlantReport.Server.Reports;

public interface IIndustrialReportAdapter
{
    IReadOnlyList<ReportOption> Discover(IReadOnlyList<TableInfo> tables);
}

public sealed record ReportOption(ReportKind Kind, string Table, string Label, bool IsBatch = false)
{
    public IReadOnlyList<string> TimeColumns { get; init; } = [];
    public string? DefaultTimeColumn { get; init; }
    public string? UserColumn { get; init; }
    public bool CanSearchText { get; init; }
    public bool HasPrimaryKey { get; init; }
}

public sealed class BeijerReportAdapter : IIndustrialReportAdapter
{
    public IReadOnlyList<ReportOption> Discover(IReadOnlyList<TableInfo> tables) =>
        tables.SelectMany(t => Describe(t)).ToList();

    private static IEnumerable<ReportOption> Describe(TableInfo table)
    {
        bool Named(string name) => table.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        bool Has(Func<ColumnInfo, bool> type, params string[] names) =>
            table.Columns.Any(c => type(c) && names.Contains(c.Name, StringComparer.OrdinalIgnoreCase));

        if (Named("AuditLog") && Has(c => c.IsDateTime, "TimeStamp") && Has(c => c.IsText, "Message", "Description"))
            yield return new(ReportKind.AuditTrail, table.FullName, "Audit trail");
        if (Named("AlarmServer") && Has(c => c.IsDateTime, "ActiveTime", "StartTime", "ActivationTime") &&
            Has(c => c.IsText, "Text", "AlarmText", "Message", "Description"))
            yield return new(ReportKind.Alarms, table.FullName, "Alarms");
        if (table.Name.StartsWith("BatchHeader_", StringComparison.OrdinalIgnoreCase) &&
            Has(c => c.IsDateTime, "TimeStamp", "Time", "BatchStartTime") &&
            Has(c => c.IsText || c.IsNumeric, "BatchNo", "BatchNumber"))
            yield return new(ReportKind.DataLog, table.FullName, "Batch", IsBatch: true);
    }
}

public static class ReportCatalog
{
    public static IReadOnlyList<ReportOption> Describe(
        IReadOnlyList<TableInfo> tables, IEnumerable<IIndustrialReportAdapter> adapters)
    {
        var mapped = adapters.SelectMany(a => a.Discover(tables)).ToLookup(o => o.Table, StringComparer.Ordinal);
        return tables.SelectMany(table =>
        {
            var options = mapped[table.FullName].DistinctBy(o => o.Kind).ToArray();
            if (options.Length == 0)
                options = [new(ReportKind.DataLog, table.FullName, "Data log")];
            return options.Select(option =>
            {
                var template = ReportTemplate.For(option.Kind);
                return option with
                {
                    TimeColumns = table.Columns.Where(c => c.IsDateTime).Select(c => c.Name).ToArray(),
                    DefaultTimeColumn = DefaultTime(table, option)?.Name,
                    UserColumn = template.FindUserColumn(table)?.Name,
                    CanSearchText = table.Columns.Any(c => c.IsText),
                    HasPrimaryKey = table.Columns.Any(c => c.KeyOrdinal > 0)
                };
            });
        }).OrderBy(o => o.Table, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static ColumnInfo? DefaultTime(TableInfo table, ReportOption option) =>
        (option.IsBatch ? table.Columns.FirstOrDefault(c => c.IsDateTime &&
            c.Name.Equals("BatchStartTime", StringComparison.OrdinalIgnoreCase)) : null)
            ?? ReportTemplate.For(option.Kind).FindTimeColumn(table);

    public static ColumnInfo? ResolveTime(TableInfo table, ReportOption option, string? selected) =>
        string.IsNullOrEmpty(selected) ? DefaultTime(table, option)
            : table.Columns.FirstOrDefault(c => c.IsDateTime && c.Name.Equals(selected, StringComparison.Ordinal))
                ?? throw new ArgumentException("Select a date/time column from the report table.");
}
