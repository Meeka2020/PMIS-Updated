using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;

namespace PMIS.Controllers;

public class DashboardController(ProjectAccess access, PMISDbContext db) : Controller
{
    [SponsorAccess]
    public async Task<IActionResult> Index(int timelinePage = 1)
    {
        if (User.IsInRole(Role.ProjectSponsor))
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var sponsorId)) return Forbid();
            var charters = await access.SponsorCharters(sponsorId, ProjectCharter.Submitted).CountAsync();
            var decisions = await access.SponsorDecisions(sponsorId).CountAsync(request => request.Status == ProjectDecision.Submitted);
            return View("Sponsor", (charters, decisions));
        }
        if (User.IsInRole(Role.SystemAdministrator) && !Role.ProjectRoles.Split(',').Any(User.IsInRole))
            return RedirectToAction("Users", "Account");

        var visible = access.For(User).AsNoTracking();
        var today = DateTime.Today;
        var scheduleStatus = PortfolioDisplay.ScheduleStatusOn(today).Compile();
        var records = await visible.OrderBy(project => project.StartDate).ThenBy(project => project.ProjectID).Summaries().ToListAsync();
        var projects = records.Select(item => item with { ScheduleStatus = scheduleStatus(item.Project) }).ToList();
        var upcomingMilestones = await visible.UpcomingMilestonesAsync(today);
        var assignedCount = projects.Sum(project => project.TaskCount);
        var completedCount = projects.Sum(project => project.CompletedTasks);
        var onHoldCount = projects.Sum(project => project.OnHoldTasks);
        if (Role.IsTaskContributor(User) && !Role.DepartmentManagers.Split(',').Any(User.IsInRole) &&
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
        {
            var assigned = visible.SelectMany(project => project.Tasks).Where(task => task.AssigneeId == accountId ||
                task.AdditionalAssignees.Any(item => item.UserId == accountId));
            var counts = await assigned.GroupBy(_ => 1).Select(group => new
            {
                Assigned = group.Count(),
                Completed = group.Count(task => task.Status == ProjectTask.CompletedStatus),
                OnHold = group.Count(task => task.Status == ProjectTask.OnHoldStatus)
            }).SingleOrDefaultAsync();
            assignedCount = counts?.Assigned ?? 0;
            completedCount = counts?.Completed ?? 0;
            onHoldCount = counts?.OnHold ?? 0;
        }
        ViewData["TimelinePage"] = timelinePage;
        var unresolved = db.ProjectIssues.AsNoTracking().Where(issue =>
            (issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress) &&
            visible.Any(project => project.ProjectID == issue.ProjectId));
        var issueCount = await unresolved.CountAsync();
        var openIssues = await unresolved.OrderByDescending(issue => issue.ReportedAt).ThenByDescending(issue => issue.Id)
            .Take(3).Select(issue => new DashboardIssue(issue.Id, issue.Project.ProjectName, issue.Title,
                issue.Severity, issue.Status, issue.DueDate)).ToListAsync();
        var risks = await db.ProjectRisks.AsNoTracking().Include(risk => risk.Project)
            .Where(risk => risk.SignalKey == null && (risk.Status == RiskStatus.Open || risk.Status == RiskStatus.Monitoring) &&
                visible.Any(project => project.ProjectID == risk.ProjectId))
            .OrderByDescending(risk => risk.ReportedAt).ThenByDescending(risk => risk.Id).Take(3).ToListAsync();
        var alerts = new List<DashboardDecisionAlert>();
        if (User.IsInRole(Role.Manager) && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var managerId))
        {
            var mine = visible.Where(project => project.ManagerID == managerId);
            alerts.AddRange(await db.ProjectCharters.AsNoTracking()
                .Where(charter => charter.Status == ProjectCharter.Rejected &&
                    mine.Any(project => project.ProjectID == charter.ProjectId))
                .OrderByDescending(charter => charter.DecidedAt)
                .Select(charter => new DashboardDecisionAlert(charter.ProjectId, charter.Project.ProjectName,
                    "Charter rejected", charter.DecisionNote, "Charter")).ToListAsync());
            alerts.AddRange(await db.ProjectDecisions.AsNoTracking()
                .Where(item => (item.Kind == ProjectDecisionKind.Extension || item.Kind == ProjectDecisionKind.Cancellation) &&
                    item.Status == ProjectDecision.Cancelled && item.Project.ProjectStatus == Project.CancelledStatus &&
                    mine.Any(project => project.ProjectID == item.ProjectId))
                .OrderByDescending(item => item.DecidedAt)
                .Select(item => new DashboardDecisionAlert(item.ProjectId, item.Project.ProjectName,
                    "Project cancelled", item.DecisionReason, "Details")).ToListAsync());
            alerts.AddRange(await db.ProjectDecisions.AsNoTracking()
                .Where(item => item.Kind == ProjectDecisionKind.Deferral && item.Status == ProjectDecision.Approved &&
                    item.Project.ProjectStatus == Project.DeferredStatus &&
                    mine.Any(project => project.ProjectID == item.ProjectId))
                .OrderByDescending(item => item.DecidedAt)
                .Select(item => new DashboardDecisionAlert(item.ProjectId, item.Project.ProjectName,
                    "Project deferred", item.DecisionReason, "Details")).ToListAsync());
        }
        return View(new DashboardViewModel(projects, assignedCount, completedCount, onHoldCount,
            upcomingMilestones, upcomingMilestones.Count(item => item.IsDueSoon(today)), issueCount, openIssues, risks, alerts));
    }
}
