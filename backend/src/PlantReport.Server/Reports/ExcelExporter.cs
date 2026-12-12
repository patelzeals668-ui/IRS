using ClosedXML.Excel;

namespace PlantReport.Server.Reports;

public static class ExcelExporter
{
    private const int AutoFitSampleRows = 500;

    public static byte[] Render(ExportContext ctx)
    {
        var result = ctx.Result;
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Report");

        var r = 1;
        ws.Cell(r, 1).Value = result.Title;
        ws.Cell(r, 1).Style.Font.SetBold().Font.SetFontSize(14);
        r++;
        if (ctx.Trial)
        {
            ws.Cell(r, 1).Value = "TRIAL VERSION - NOT FOR PRODUCTION USE";
            ws.Cell(r, 1).Style.Font.SetBold().Font.SetFontColor(XLColor.Red);
            r++;
        }
        foreach (var (label, value) in new[]
                 {
                     ("Site", ctx.SiteName), ("Database", result.Database), ("Source table", result.Table),
                     ("Period", ctx.PeriodText), ("Filters", ctx.FiltersText),
                     ("Records", ctx.Truncated ? $"{result.Rows.Count} of {result.Total} (export limit reached)" : result.Total.ToString()),
                     ("Printed", ctx.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss")), ("Printed by", ctx.GeneratedBy),
                     ("Generated with", $"PlantReport {ctx.AppVersion}"),
                 })
        {
            ws.Cell(r, 1).Value = label;
            ws.Cell(r, 1).Style.Font.SetBold();
            ws.Cell(r, 2).Value = value;
            r++;
        }
        r++;

        var headerRow = r;
        for (var c = 0; c < result.Columns.Count; c++)
            ws.Cell(headerRow, c + 1).Value = result.Columns[c].Title;
        var header = ws.Range(headerRow, 1, headerRow, Math.Max(1, result.Columns.Count));
        header.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#1D3F8A"));

        for (var i = 0; i < result.Rows.Count; i++)
        {
            var row = result.Rows[i];
            for (var c = 0; c < row.Length; c++)
            {
                var cell = ws.Cell(headerRow + 1 + i, c + 1);
                switch (row[c])
                {
                    case null: break;
                    case DateTime dt:
                        cell.Value = dt;
                        cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss.000";
                        break;
                    case DateTimeOffset offset: cell.Value = ReportService.Format(offset); break;
                    case long whole when whole is > 999_999_999_999_999L or < -999_999_999_999_999L:
                        cell.Value = ReportService.Format(whole);
                        break;
                    case decimal number when !CanRepresentInExcel(number):
                        cell.Value = ReportService.Format(number);
                        break;
                    case bool b: cell.Value = b; break;
                    case byte or short or int or long or float or double or decimal:
                        cell.Value = Convert.ToDouble(row[c]);
                        break;
                    default: cell.Value = row[c]!.ToString(); break;
                }
            }
        }

        if (result.Columns.Count > 0)
        {
            var lastRow = headerRow + Math.Max(1, result.Rows.Count);
            ws.Range(headerRow, 1, lastRow, result.Columns.Count).SetAutoFilter();
            ws.SheetView.FreezeRows(headerRow);
            ws.Columns(1, result.Columns.Count).AdjustToContents(headerRow, Math.Min(lastRow, headerRow + AutoFitSampleRows));
        }

        if (result.Summary is { Rows.Count: > 0 } summary)
        {
            var s = wb.AddWorksheet("Summary");
            s.Cell(1, 1).Value = summary.Title;
            s.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(12);
            for (var c = 0; c < summary.Columns.Count; c++)
            {
                s.Cell(3, c + 1).Value = summary.Columns[c];
                s.Cell(3, c + 1).Style.Font.SetBold();
            }
            for (var i = 0; i < summary.Rows.Count; i++)
                for (var c = 0; c < summary.Rows[i].Length; c++)
                {
                    var text = summary.Rows[i][c];
                    if (c > 0 && double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
                        s.Cell(4 + i, c + 1).Value = d;
                    else
                        s.Cell(4 + i, c + 1).Value = text;
                }
            s.Columns().AdjustToContents();
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static bool CanRepresentInExcel(decimal value) =>
        decimal.TryParse(((double)value).ToString("G15", System.Globalization.CultureInfo.InvariantCulture),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var converted)
        && converted == value;
}
