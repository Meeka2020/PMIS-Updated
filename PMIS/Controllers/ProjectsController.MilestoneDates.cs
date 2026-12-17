using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class ProjectsController
{
    private IQueryable<int> MilestonesWithActiveDelay(int projectId) =>
        db.ProjectRisks.Where(risk => risk.ProjectId == projectId && risk.Kind == RiskKind.MilestoneDelay &&
            risk.SourceModule == "Milestones" && risk.SourceRecordId != null &&
            (risk.Status == RiskStatus.Open || risk.Status == RiskStatus.Monitoring))
            .Select(risk => risk.SourceRecordId!.Value);

    private async Task LoadMilestoneDateRequests(Project project)
    {
        var ids = project.Milestones.Select(item => item.Id).ToArray();
        ViewData["MilestoneDelayIds"] = (await MilestonesWithActiveDelay(project.ProjectID).ToListAsync()).ToHashSet();
        ViewData["MilestoneDateRequests"] = (await db.MilestoneDateRequests.AsNoTracking()
            .Where(item => ids.Contains(item.MilestoneId))
            .OrderByDescending(item => item.RequestedAt).ThenByDescending(item => item.Id).ToListAsync())
            .ToLookup(item => item.MilestoneId);
    }

    [HttpPost, Authorize(Roles = Role.Staff)]
    public async Task<IActionResult> RequestMilestoneDate(int id, int milestoneId, DateOnly? proposedDate, string? reason)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var project = await MilestoneProject(id);
        var milestone = project?.Milestones.SingleOrDefault(item => item.Id == milestoneId);
        if (project is null || milestone is null) return NotFound();
        if (!CanSubmitDecision(project) || milestone.StatusOn(TodayInJamaica(),
                project.Tasks.Where(task => task.MilestoneId == milestoneId).ToList()) != "Overdue" ||
            !await MilestonesWithActiveDelay(id).ContainsAsync(milestoneId))
            return MilestoneDateResult(id, milestoneId, "Only overdue milestones with an active milestone delay risk can be rescheduled here.", error: true);
        reason = reason?.Trim();
        if (!ModelState.IsValid || proposedDate is not { } date || date < TodayInJamaica() ||
            reason is not { Length: > 0 and <= 1000 })
            return MilestoneDateResult(id, milestoneId, "Choose a date of today or later and enter a reason up to 1,000 characters.", error: true);

        db.MilestoneDateRequests.Add(new MilestoneDateRequest
        {
            MilestoneId = milestoneId, RequestedById = account, RequestedAt = DateTime.UtcNow,
            PreviousDate = milestone.TargetDate, ProposedDate = date, Reason = reason
        });
        milestone.Version = Guid.NewGuid();
        project.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return MilestoneDateResult(id, milestoneId, "A date request is already awaiting manager review.", error: true);
        }
        catch (DbUpdateConcurrencyException) { return Conflict("The milestone changed. Refresh the page before requesting a date."); }
        return MilestoneDateResult(id, milestoneId, "Milestone date request sent to the project manager.");
    }

    [HttpPost, Authorize(Roles = Role.Manager)]
    public async Task<IActionResult> DecideMilestoneDate(int id, int requestId, Guid version, bool approve, string? reason)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var project = await MilestoneProject(id);
        if (project is null || project.ManagerID != account) return NotFound();
        var milestoneIds = project.Milestones.Select(item => item.Id).ToArray();
        var request = await db.MilestoneDateRequests.SingleOrDefaultAsync(item => item.Id == requestId &&
            milestoneIds.Contains(item.MilestoneId));
        if (request is null) return NotFound();
        if (!ModelState.IsValid || !CanSubmitDecision(project) || request.Status != ProjectDecision.Submitted || request.Version != version)
            return Conflict("The milestone request or project changed. Refresh the page.");
        var milestone = project.Milestones.Single(item => item.Id == request.MilestoneId);
        reason = reason?.Trim();
        if (reason is not { Length: > 0 and <= 1000 })
            return MilestoneDateResult(id, milestone.Id, "Enter a decision reason up to 1,000 characters.", error: true);
        if (approve && request.ProposedDate > DateOnly.FromDateTime(project.EndDate))
            return MilestoneDateResult(id, milestone.Id, "Obtain sponsor approval for a project extension before approving a milestone date beyond the project end date.", error: true);
        if (approve && (milestone.TargetDate != request.PreviousDate || request.ProposedDate < TodayInJamaica() ||
                milestone.StatusOn(TodayInJamaica(), project.Tasks.Where(task => task.MilestoneId == milestone.Id).ToList()) != "Overdue"))
            return MilestoneDateResult(id, milestone.Id, "The schedule changed or the proposed date is no longer valid. Reject this request to allow a new one.", error: true);

        request.Status = approve ? ProjectDecision.Approved : ProjectDecision.Rejected;
        request.DecisionReason = reason;
        request.DecidedById = account;
        request.DecidedAt = DateTime.UtcNow;
        request.Version = Guid.NewGuid();
        if (approve) milestone.TargetDate = request.ProposedDate;
        milestone.Version = Guid.NewGuid();
        project.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The milestone changed. Refresh it before deciding."); }
        return MilestoneDateResult(id, milestone.Id, "Milestone date decision recorded.");
    }

    private IActionResult MilestoneDateResult(int id, int milestoneId, string message, bool error = false)
    {
        TempData[error ? "Error" : "Notice"] = message;
        return RedirectToAction(nameof(Details), null, new { id, view = "milestones", milestoneId }, $"milestone-{milestoneId}");
    }
}
