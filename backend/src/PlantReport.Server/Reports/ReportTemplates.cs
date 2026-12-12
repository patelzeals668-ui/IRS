using PlantReport.Server.Source;

namespace PlantReport.Server.Reports;

/// <summary>Knowledge of BDC table layouts. Unknown layouts fall back to auto-detection.</summary>
public sealed record ReportTemplate(
    ReportKind Kind,
    string Title,
    string? DefaultTable,
    string[] PreferredTimeColumns,
    string[] PreferredUserColumns,
    string[] PreferredColumnOrder,
    IReadOnlyDictionary<string, string> ColumnTitles,
    string[] SummaryGroupColumns,
    string? SummaryTitle)
{
    private static readonly string[] HiddenColumns = ["Id"];
    private static readonly string[] CommonTimeColumns = ["TimeStamp", "Timestamp", "DateTime", "Time", "LogTime", "Date"];
    private static readonly string[] CommonUserColumns = ["UserName", "User", "Operator", "LoggedUser"];

    public static readonly ReportTemplate AuditTrail = new(
        ReportKind.AuditTrail, "Audit Trail Report", "AuditLog",
        CommonTimeColumns, CommonUserColumns,
        ["TimeStamp", "UserName", "Description", "Message", "ValueBefore", "ValueAfter"],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TimeStamp"] = "Date / Time", ["UserName"] = "User", ["Message"] = "Parameter",
            ["ValueBefore"] = "Old Value", ["ValueAfter"] = "New Value",
        },
        ["UserName", "User"], "Events by user");

    public static readonly ReportTemplate Alarms = new(
        ReportKind.Alarms, "Alarm Report", "AlarmServer",
        ["ActiveTime", "StartTime", "ActivationTime", .. CommonTimeColumns], ["AcknowledgedBy", .. CommonUserColumns],
        ["ActiveTime", "Text", "AlarmGroup", "Priority", "State", "InactiveTime", "AcknowledgeTime", "AcknowledgedBy"],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ActiveTime"] = "Active", ["InactiveTime"] = "Inactive", ["AcknowledgeTime"] = "Acknowledged",
            ["AcknowledgedBy"] = "Ack. By", ["AlarmGroup"] = "Group", ["Text"] = "Alarm",
        },
        ["Text", "AlarmText", "Message", "Description"], "Most frequent alarms");

    public static readonly ReportTemplate DataLog = new(
        ReportKind.DataLog, "Data Log Report", null,
        CommonTimeColumns, CommonUserColumns, ["TimeStamp", "Time", "DateTime"],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["TimeStamp"] = "Date / Time" },
        [], "Statistics");

    public static ReportTemplate For(ReportKind kind) => kind switch
    {
        ReportKind.AuditTrail => AuditTrail,
        ReportKind.Alarms => Alarms,
        _ => DataLog,
    };

    public ColumnInfo? FindTimeColumn(TableInfo table) =>
        FindPreferred(table, PreferredTimeColumns, c => c.IsDateTime) ?? table.Columns.FirstOrDefault(c => c.IsDateTime);

    public ColumnInfo? FindUserColumn(TableInfo table) => FindPreferred(table, PreferredUserColumns, c => c.IsText);

    public ColumnInfo? FindSummaryGroupColumn(TableInfo table) => FindPreferred(table, SummaryGroupColumns, c => c.IsText);

    public IReadOnlyList<ColumnInfo> OrderColumns(TableInfo table, ColumnInfo? timeColumn)
    {
        var visible = table.Columns.Where(c => !HiddenColumns.Contains(c.Name, StringComparer.OrdinalIgnoreCase) || table.Columns.Count == 1).ToList();
        int Rank(ColumnInfo c)
        {
            if (timeColumn is not null && c.Name == timeColumn.Name) return -1;
            var i = Array.FindIndex(PreferredColumnOrder, p => p.Equals(c.Name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 ? i : PreferredColumnOrder.Length + c.Ordinal;
        }
        return visible.OrderBy(Rank).ToList();
    }

    public string TitleFor(ColumnInfo column) => ColumnTitles.TryGetValue(column.Name, out var t) ? t : column.Name;

    private static ColumnInfo? FindPreferred(TableInfo table, string[] names, Func<ColumnInfo, bool> predicate) =>
        names.Select(n => table.Columns.FirstOrDefault(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase) && predicate(c)))
             .FirstOrDefault(c => c is not null);
}
