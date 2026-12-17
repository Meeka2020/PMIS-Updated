using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using PMIS.Models;

namespace PMIS.Services;

internal static class MilestoneExport
{
    private static readonly string[] Headings =
    [
        "Milestone Name", "Project Name", "Target Date", "Milestone Status",
        "Progress (%)", "Milestone Owner", "Completed Linked Tasks", "Total Linked Tasks"
    ];

    public static byte[] CreateCsv(IReadOnlyList<PortfolioMilestone> rows)
    {
        var csv = new StringBuilder("\uFEFF").AppendJoin(',', Headings).Append("\r\n");
        foreach (var row in rows)
        {
            csv.AppendJoin(',', CsvCell(row.Title), CsvCell(row.ProjectName),
                row.TargetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), CsvCell(row.Status),
                row.Progress?.ToString(CultureInfo.InvariantCulture) ?? "", CsvCell(row.Owner),
                row.CompletedTasks.ToString(CultureInfo.InvariantCulture), row.TaskCount.ToString(CultureInfo.InvariantCulture))
                .Append("\r\n");
        }

        return Encoding.UTF8.GetBytes(csv.ToString());
    }

    public static byte[] CreateWorkbook(IReadOnlyList<PortfolioMilestone> rows, Stream logo)
    {
        const int headerRow = 6;
        var navy = XLColor.FromHtml("#0B2346");
        var blue = XLColor.FromHtml("#164578");
        var paleBlue = XLColor.FromHtml("#EDF4FC");
        var gold = XLColor.FromHtml("#E9A91B");

        using var workbook = new XLWorkbook();
        workbook.Properties.Title = "JCF PMIS Milestones Report";
        workbook.Properties.Author = "Jamaica Constabulary Force";
        var sheet = workbook.Worksheets.Add("Milestones");
        sheet.ShowGridLines = false;
        sheet.Style.Font.FontName = "Calibri";
        sheet.Style.Font.FontSize = 11;
        sheet.Style.Font.FontColor = navy;
        sheet.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        int[] widths = [34, 42, 16, 19, 16, 25, 20, 19];
        for (var index = 0; index < widths.Length; index++)
            sheet.Column(index + 1).Width = widths[index];

        var banner = sheet.Range("A1:H3");
        banner.Style.Fill.BackgroundColor = navy;
        banner.Style.Font.FontColor = XLColor.White;
        sheet.Row(1).Height = 22;
        sheet.Row(2).Height = 29;
        sheet.Row(3).Height = 22;
        sheet.Range("A1:A3").Merge();
        var picture = sheet.AddPicture(logo, "JCF Crest").MoveTo(sheet.Cell("A1"), 16, 6);
        picture.Scale(86d / Math.Max(picture.Width, picture.Height));

        var organization = sheet.Range("B1:H1").Merge();
        organization.FirstCell().Value = "Jamaica Constabulary Force";
        organization.Style.Font.FontColor = XLColor.FromHtml("#FFD470");
        organization.Style.Font.Bold = true;
        var title = sheet.Range("B2:H2").Merge();
        title.FirstCell().Value = "Milestones Report";
        title.Style.Font.FontSize = 22;
        title.Style.Font.Bold = true;
        sheet.Range("B3:H3").Merge().FirstCell().Value = "Project Management Information System";
        sheet.Row(4).Height = 3;
        sheet.Range("A4:H4").Style.Fill.BackgroundColor = gold;

        var summary = sheet.Range("A5:H5").Merge();
        var date = JamaicaTime.FromUtc(DateTime.UtcNow).ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        summary.FirstCell().Value = $"Exported {date} (Jamaica time)  |  {rows.Count:N0} matching {(rows.Count == 1 ? "milestone" : "milestones")}";
        summary.Style.Fill.BackgroundColor = paleBlue;
        summary.Style.Alignment.Indent = 1;
        sheet.Row(5).Height = 24;

        for (var index = 0; index < Headings.Length; index++)
            sheet.Cell(headerRow, index + 1).Value = Headings[index];
        var headers = sheet.Range(headerRow, 1, headerRow, Headings.Length);
        headers.Style.Fill.BackgroundColor = blue;
        headers.Style.Font.FontColor = XLColor.White;
        headers.Style.Font.Bold = true;
        headers.Style.Alignment.WrapText = true;
        sheet.Row(headerRow).Height = 34;
        sheet.SheetView.FreezeRows(headerRow);

        for (var index = 0; index < rows.Count; index++)
        {
            var milestone = rows[index];
            var number = headerRow + index + 1;
            var cells = sheet.Range(number, 1, number, Headings.Length);
            cells.Style.Fill.BackgroundColor = index % 2 == 0 ? XLColor.White : paleBlue;
            cells.Style.Alignment.WrapText = true;
            cells.Cell(1, 1).Value = milestone.Title;
            cells.Cell(1, 2).Value = milestone.ProjectName;
            cells.Cell(1, 3).Value = milestone.TargetDate.Date;
            cells.Cell(1, 4).Value = milestone.Status;
            if (milestone.Progress is decimal progress)
                cells.Cell(1, 5).Value = progress / 100m;
            cells.Cell(1, 6).Value = milestone.Owner;
            cells.Cell(1, 7).Value = milestone.CompletedTasks;
            cells.Cell(1, 8).Value = milestone.TaskCount;
        }

        sheet.Column(3).Style.DateFormat.Format = "dd mmm yyyy";
        sheet.Column(5).Style.NumberFormat.Format = "0.0%";
        if (rows.Count > 0)
            sheet.Range(headerRow, 1, headerRow + rows.Count, Headings.Length).SetAutoFilter();
        else
            sheet.Range("A7:H7").Merge().FirstCell().Value = "No milestones match the selected filters.";

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static string CsvCell(string value)
    {
        var trimmed = value.TrimStart();
        if ((trimmed.Length > 0 && "=+-@".Contains(trimmed[0])) ||
            value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
