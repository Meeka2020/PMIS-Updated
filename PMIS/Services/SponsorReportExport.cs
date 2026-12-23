using ClosedXML.Excel;
using PMIS.Models;

namespace PMIS.Services;

internal static class SponsorReportExport
{
    internal static byte[] CreateWorkbook(SponsorDecisionReport report)
    {
        using var workbook = new XLWorkbook();
        workbook.Properties.Title = "JCF PMIS Sponsor Decision Report";
        var summary = workbook.Worksheets.Add("Decision totals");
        var details = workbook.Worksheets.Add("Decision details");
        PrepareSheet(summary, report, [28, 14, 22, 24, 14],
            ["Request type", "Approved", "Rejected or returned", "Cancellation confirmed", "Total"]);
        PrepareSheet(details, report, [24, 20, 38, 24, 25, 58],
            ["Date and time", "Project code", "Project name", "Request type", "Outcome", "Decision reason"]);

        var row = 6;
        foreach (var total in report.Totals)
        {
            summary.Cell(row, 1).Value = total.Category;
            summary.Cell(row, 2).Value = total.Approved;
            summary.Cell(row, 3).Value = total.Rejected;
            summary.Cell(row, 4).Value = total.Cancelled;
            summary.Cell(row, 5).Value = total.Total;
            row++;
        }
        summary.Range(row + 1, 1, row + 1, 3).Merge().FirstCell().Value = "Resumption requests submitted during the period";
        summary.Cell(row + 1, 4).Value = report.ResumptionRequests;
        summary.Range(row + 2, 1, row + 2, 3).Merge().FirstCell().Value = "Distinct projects with charter approval";
        summary.Cell(row + 2, 4).Value = report.CharterProjects(ProjectCharter.Approved);
        summary.Range(row + 3, 1, row + 3, 3).Merge().FirstCell().Value = "Distinct projects with charter rejection";
        summary.Cell(row + 3, 4).Value = report.CharterProjects(ProjectCharter.Rejected);

        row = 6;
        foreach (var entry in report.Entries)
        {
            details.Cell(row, 1).Value = JamaicaTime.FromUtc(entry.DecidedAt).DateTime;
            details.Cell(row, 2).Value = entry.ProjectCode;
            details.Cell(row, 3).Value = entry.ProjectName;
            details.Cell(row, 4).Value = entry.Category;
            details.Cell(row, 5).Value = entry.OutcomeLabel;
            details.Cell(row, 6).Value = entry.Reason ?? "";
            row++;
        }
        if (row > 6)
        {
            details.Range(6, 1, row - 1, 1).Style.DateFormat.Format = "dd mmm yyyy hh:mm";
            details.Range(6, 2, row - 1, 6).Style.Alignment.WrapText = true;
            details.Rows(6, row - 1).AdjustToContents(2, 6);
            details.Range(5, 1, row - 1, 6).SetAutoFilter();
        }
        else
        {
            details.Cell(6, 1).Value = "No decisions in this period.";
        }

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static void PrepareSheet(IXLWorksheet sheet, SponsorDecisionReport report, int[] widths, string[] labels)
    {
        sheet.ShowGridLines = false;
        sheet.Range(1, 1, 1, widths.Length).Merge().FirstCell().Value = "JCF PMIS Sponsor Decision Report";
        sheet.Row(1).Style.Font.Bold = true;
        sheet.Row(1).Style.Font.FontSize = 17;
        sheet.Row(1).Height = 24;
        sheet.Range(2, 1, 2, widths.Length).Merge().FirstCell().Value = report.SponsorName;
        sheet.Range(3, 1, 3, widths.Length).Merge().FirstCell().Value =
            $"{report.From:dd MMM yyyy} to {report.To:dd MMM yyyy} (Jamaica time)";
        for (var index = 0; index < widths.Length; index++)
        {
            sheet.Column(index + 1).Width = widths[index];
            sheet.Cell(5, index + 1).Value = labels[index];
        }
        var headings = sheet.Range(5, 1, 5, widths.Length);
        headings.Style.Fill.BackgroundColor = XLColor.FromHtml("#164578");
        headings.Style.Font.FontColor = XLColor.White;
        headings.Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(5);
    }
}
