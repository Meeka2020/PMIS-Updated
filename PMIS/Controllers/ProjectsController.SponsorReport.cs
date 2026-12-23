using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;
using PMIS.Services;

namespace PMIS.Controllers;

public partial class ProjectsController
{
    [HttpGet, SponsorAccess]
    public async Task<IActionResult> SponsorReport(DateOnly? from, DateOnly? to, bool export = false)
    {
        var sponsor = await users.GetUserAsync(User);
        if (sponsor is null || !await access.CanAccessSponsorWorkspace(User)) return Forbid();

        var today = TodayInJamaica();
        var start = from ?? new DateOnly(today.Year, today.Month, 1);
        var end = to ?? today;
        if (end < start || start == DateOnly.MinValue || end == DateOnly.MaxValue)
            ModelState.AddModelError("", "Enter a valid start and end date in chronological order.");
        if (!ModelState.IsValid)
            return View(new SponsorDecisionReport(start, end, sponsor.DisplayName, [], [], 0));

        var fromUtc = JamaicaTime.UtcStartOfDay(start);
        var untilUtc = JamaicaTime.UtcStartOfDay(end.AddDays(1));
        var entries = await db.CharterDecisions.AsNoTracking()
            .Where(item => item.SponsorId == sponsor.Id && item.DecidedAt >= fromUtc && item.DecidedAt < untilUtc)
            .Select(item => new SponsorReportEntry(item.Project.ProjectCode, item.Project.ProjectName,
                "Charter review", item.Status, item.DecidedAt, item.DecisionNote)).ToListAsync();
        var decisions = await db.ProjectDecisions.AsNoTracking()
            .Where(item => !item.ManagerReview && item.DecidedById == sponsor.Id &&
                item.DecidedAt >= fromUtc && item.DecidedAt < untilUtc &&
                (item.Status == ProjectDecision.Approved || item.Status == ProjectDecision.Rejected ||
                 item.Status == ProjectDecision.Cancelled &&
                 (item.Kind == ProjectDecisionKind.Cancellation || item.Kind == ProjectDecisionKind.Extension)))
            .Include(item => item.Project).ToListAsync();
        // Cancelling a project also closes its pending requests at the same timestamp.
        var cancellations = decisions.Where(item => item.Status == ProjectDecision.Cancelled)
            .GroupBy(item => (item.ProjectId, item.DecidedAt))
            .Select(group => group.OrderByDescending(item => item.Kind == ProjectDecisionKind.Cancellation).First());
        entries.AddRange(decisions.Where(item => item.Status != ProjectDecision.Cancelled).Concat(cancellations)
            .Select(item => new SponsorReportEntry(item.Project.ProjectCode, item.Project.ProjectName,
                item.Status == ProjectDecision.Cancelled ? "Project cancellation" : item.KindLabel,
                item.Status, item.DecidedAt!.Value, item.DecisionReason)));

        var byCategory = entries.ToLookup(item => item.Category);
        string[] categories = ["Charter review", "Change request", "Schedule extension", "Project deferral",
            "Project resumption", "Project cancellation", "Closeout"];
        var totals = categories.Select(category => new SponsorReportTotals(category,
            byCategory[category].Count(item => item.Outcome == ProjectDecision.Approved),
            byCategory[category].Count(item => item.Outcome == ProjectDecision.Rejected),
            byCategory[category].Count(item => item.Outcome == ProjectDecision.Cancelled))).ToArray();
        var resumptionRequests = await access.SponsorDecisions(sponsor.Id).CountAsync(item =>
            item.Kind == ProjectDecisionKind.Resumption && item.SubmittedAt >= fromUtc && item.SubmittedAt < untilUtc);
        var report = new SponsorDecisionReport(start, end, sponsor.DisplayName,
            entries.OrderByDescending(item => item.DecidedAt).ThenBy(item => item.ProjectCode).ToArray(),
            totals, resumptionRequests);
        if (export)
            return File(SponsorReportExport.CreateWorkbook(report),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"pmis-sponsor-decisions-{start:yyyy-MM-dd}-to-{end:yyyy-MM-dd}.xlsx");
        return View(report);
    }
}
