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
        var alerts = new List<DashboardDecisionAlert>();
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

            var deferrals = await db.ProjectDecisions.AsNoTracking()
                .Where(item => item.SubmittedById == accountId && item.ResolvedAt == null &&
                    (item.Status == ProjectDecision.Submitted || item.Status == ProjectDecision.Approved) &&
                    visible.Any(project => project.ProjectID == item.ProjectId && project.ProjectStatus != Project.CancelledStatus) &&
                    (item.Kind == ProjectDecisionKind.TaskDeferral &&
                        assigned.Any(task => task.ProjectId == item.ProjectId && task.Id == item.TargetId) ||
                     item.Kind == ProjectDecisionKind.MilestoneDeferral &&
                        db.Milestones.Any(milestone => milestone.ProjectId == item.ProjectId && milestone.Id == item.TargetId &&
                            (milestone.OwnerId == accountId || assigned.Any(task => task.ProjectId == item.ProjectId &&
                                task.MilestoneId == milestone.Id && task.Status != ProjectTask.CancelledStatus)))))
                .OrderByDescending(item => item.Status == ProjectDecision.Submitted)
                .ThenByDescending(item => item.SubmittedAt).ThenByDescending(item => item.Id)
                .Select(item => new { item.Id, item.ProjectId, item.Project.ProjectName, item.TargetId, item.TargetName,
                    item.Kind, item.Status, item.ManagerReview, item.ProposedEndDate }).ToListAsync();
            alerts.AddRange(deferrals.Select(item => new DashboardDecisionAlert(item.ProjectId, item.ProjectName,
                $"{(item.Status == ProjectDecision.Submitted ? "Deferral requested" : "Deferral approved")} · {item.TargetName ?? "Assigned work"}",
                item.Status == ProjectDecision.Submitted
                    ? (item.ManagerReview ? "Awaiting Project Manager decision" : "Awaiting Sponsor decision")
                    : $"Approved deadline {item.ProposedEndDate:dd MMM yyyy}",
                "Defer", $"deferral-{item.Id}",
                TaskId: item.Kind == ProjectDecisionKind.TaskDeferral ? item.TargetId : null,
                MilestoneId: item.Kind == ProjectDecisionKind.MilestoneDeferral ? item.TargetId : null,
                DeferralId: item.Id)));
        }
        ViewData["TimelinePage"] = timelinePage;
        var unresolved = db.ProjectIssues.AsNoTracking().Where(issue =>
            (issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress) &&
            visible.Any(project => project.ProjectID == issue.ProjectId));
        var issueCount = await unresolved.CountAsync();
        var openIssues = await unresolved.OrderByDescending(issue => issue.ReportedAt).ThenByDescending(issue => issue.Id)
            .Take(3).Select(issue => new DashboardIssue(issue.Id, issue.Project.ProjectName, issue.Title,
                issue.Severity, issue.Status, issue.DueDate)).ToListAsync();
        var registerRisks = db.ProjectRisks.AsNoTracking().Where(risk => risk.SignalKey == null &&
            risk.SourceModule == "Manual" && visible.Any(project => project.ProjectID == risk.ProjectId));
        var riskCounts = await registerRisks.GroupBy(_ => 1).Select(group => new
        {
            Resolved = group.Count(risk => risk.Status == RiskStatus.Closed),
            Unresolved = group.Count(risk => risk.Status != RiskStatus.Closed)
        }).SingleOrDefaultAsync();
        var risks = await registerRisks.Include(risk => risk.Project)
            .Where(risk => risk.Status != RiskStatus.Closed)
            .OrderByDescending(risk => risk.ReportedAt).ThenByDescending(risk => risk.Id).Take(3).ToListAsync();
        if (Role.DepartmentManagers.Split(',').Any(User.IsInRole) && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var managerId))
        {
            var mine = visible.Where(project => project.ManagerID == managerId);
            var pendingDeferrals = access.PendingDeferrals(mine).AsNoTracking();
            var pendingCount = await pendingDeferrals.CountAsync();
            ViewData["PendingDeferralCount"] = pendingCount;
            ViewData["ProjectsAwaitingDeferralCount"] = await pendingDeferrals.Select(item => item.ProjectId).Distinct().CountAsync();
            var recentDeferrals = await pendingDeferrals.OrderByDescending(item => item.SubmittedAt).ThenByDescending(item => item.Id)
                .Take(3).Select(item => new
                {
                    item.Id, item.ProjectId, item.Project.ProjectName, item.TargetName, item.ManagerReview,
                    Requester = db.Users.Where(user => user.Id == item.SubmittedById)
                        .Select(user => user.FullName ?? user.UserName).FirstOrDefault()
                }).ToListAsync();
            alerts.AddRange(recentDeferrals.Select(item => new DashboardDecisionAlert(item.ProjectId, item.ProjectName,
                $"Deferral requested · {item.TargetName ?? item.ProjectName}",
                $"Submitted by {item.Requester ?? "an assigned user"} · {(item.ManagerReview ? "Awaiting your decision" : "Awaiting Sponsor decision")}",
                "Decisions", $"request-{item.Id}", RequestId: item.Id)));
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
            var reviewToday = DateOnly.FromDateTime(JamaicaTime.FromUtc(DateTime.UtcNow).Date);
            var deferrals = await db.ProjectDecisions.AsNoTracking().Include(item => item.Project)
                .Where(item => (item.Kind == ProjectDecisionKind.Deferral || item.Kind == ProjectDecisionKind.TaskDeferral ||
                        item.Kind == ProjectDecisionKind.MilestoneDeferral) && mine.Any(project => project.ProjectID == item.ProjectId) &&
                    item.ResolvedAt == null && item.Project.ProjectStatus != Project.CancelledStatus &&
                    item.Status == ProjectDecision.Approved && (item.ReviewDate <= reviewToday ||
                         item.Kind == ProjectDecisionKind.Deferral && item.Project.ProjectStatus == Project.DeferredStatus))
                .OrderBy(item => item.ReviewDate).ThenBy(item => item.Id).ToListAsync();
            alerts.AddRange(deferrals.Select(item => new DashboardDecisionAlert(item.ProjectId, item.Project.ProjectName,
                item.ReviewDate <= reviewToday ? "Deferral review due" : "Project deferred",
                item.TargetName ?? item.DecisionReason, "Decisions", $"request-{item.Id}", RequestId: item.Id)));
            var resumptions = await db.ProjectDecisions.AsNoTracking()
                .Where(item => item.Kind == ProjectDecisionKind.Resumption && item.Status == ProjectDecision.Approved &&
                    item.ResolvedAt == null && item.Project.ProjectStatus == Project.DeferredStatus &&
                    mine.Any(project => project.ProjectID == item.ProjectId))
                .OrderBy(item => item.ProposedResumeDate)
                .Select(item => new { item.ProjectId, item.Project.ProjectName, item.ProposedResumeDate }).ToListAsync();
            alerts.AddRange(resumptions.Select(item => new DashboardDecisionAlert(item.ProjectId, item.ProjectName,
                item.ProposedResumeDate <= reviewToday ? "Approved resumption due" : "Project resumption approved",
                item.ProposedResumeDate?.ToString("dd MMM yyyy"), "Decisions")));
        }
        return View(new DashboardViewModel(projects, assignedCount, completedCount, onHoldCount,
            upcomingMilestones, upcomingMilestones.Count(item => item.IsDueSoon(today)), issueCount, openIssues, risks, alerts,
            riskCounts?.Resolved ?? 0, riskCounts?.Unresolved ?? 0));
    }
}
