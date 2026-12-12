using PlantReport.Server.Source;

namespace PlantReport.Server.Reports;

public interface IIndustrialReportAdapter
{
    IReadOnlyList<ReportOption> Discover(IReadOnlyList<TableInfo> tables);
}

public sealed record ReportOption(ReportKind Kind, string Table, string Label, bool IsBatch = false);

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
            Has(c => c.IsDateTime, "TimeStamp") && Has(c => c.IsText || c.IsNumeric, "BatchNo"))
            yield return new(ReportKind.DataLog, table.FullName, $"Batch · {table.FullName}", IsBatch: true);
        else if (Has(c => c.IsDateTime, "TimeStamp", "DateTime", "LogTime"))
            yield return new(ReportKind.DataLog, table.FullName, $"Data log · {table.FullName}");
    }
}
