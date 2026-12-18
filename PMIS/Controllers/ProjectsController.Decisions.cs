using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class ProjectsController
{
    [HttpGet, SponsorAccess, Authorize(Roles = Role.ProjectSponsor)]
    public async Task<IActionResult> DecisionQueue()
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        return View(await access.SponsorDecisions(account).AsNoTracking().Include(request => request.Project)
            .Where(request => request.Status == ProjectDecision.Submitted)
            .OrderBy(request => request.SubmittedAt).ThenBy(request => request.Id).ToListAsync());
    }

    [HttpGet, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> DeferralRequests()
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var requests = await access.PendingDeferrals(ManagedDecisionProjects(account)).AsNoTracking()
            .Include(item => item.Project).OrderByDescending(item => item.SubmittedAt).ThenByDescending(item => item.Id).ToListAsync();
        ViewData["ManagerDeferralQueue"] = true;
        ViewData["DecisionParticipants"] = await DecisionParticipants(requests);
        return View(nameof(DecisionQueue), requests);
    }

    [HttpGet, SponsorAccess, Authorize(Roles = Role.DepartmentManagers + "," + Role.ProjectSponsor)]
    public async Task<IActionResult> Decisions(int id, int? requestId)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var sponsor = User.IsInRole(Role.ProjectSponsor);
        var sponsorRequests = access.SponsorDecisions(account);
        var scope = sponsor ? db.Projects.Where(project => sponsorRequests.Any(request => request.ProjectId == project.ProjectID))
            : ManagedDecisionProjects(account);
        var projects = scope.AsNoTracking().Include(item => item.Tasks).AsQueryable();
        if (!sponsor)
            projects = projects.Include(item => item.Updates);
        var project = await projects.AsSplitQuery().SingleOrDefaultAsync(item => item.ProjectID == id);
        if (project is null) return NotFound();
        var visibleRequests = sponsor ? access.SponsorDecisions(account) : db.ProjectDecisions;
        var requests = await visibleRequests.AsNoTracking().Where(request => request.ProjectId == id)
            .OrderByDescending(request => request.SubmittedAt).ThenByDescending(request => request.Id).ToListAsync();
        ViewData["SelectedDecisionRequestId"] = requestId;
        ViewData["DeferralProjectName"] = project.ProjectName;
        ViewData["DecisionParticipants"] = await DecisionParticipants(requests);
        if (sponsor)
            return requests.Count == 0 ? NotFound() : View(new ProjectDecisionPage(project, requests, false, true, 0, 0));
        var issues = await db.ProjectIssues.CountAsync(issue => issue.ProjectId == id &&
            (issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress));
        var risks = await db.ProjectRisks.CountAsync(risk => risk.ProjectId == id && risk.SignalKey == null &&
            (risk.Status == RiskStatus.Open || risk.Status == RiskStatus.Monitoring));
        var history = await db.ProjectDateChanges.AsNoTracking().Where(item => item.ProjectId == id)
            .OrderByDescending(item => item.ChangedAt).ThenByDescending(item => item.Id).ToListAsync();
        var charter = await db.ProjectCharters.AsNoTracking().SingleOrDefaultAsync(item => item.ProjectId == id);
        var hasApprovedSponsor = charter is { Status: ProjectCharter.Approved, SponsorId: not null } &&
            charter.SponsorId != account;
        if (IsOverdueForExtension(project) && charter is null)
        {
            var sponsors = await CharterSponsors(project, account).OrderBy(item => item.UserName).ToListAsync();
            ViewData["ExtensionSponsors"] = new SelectList(sponsors, nameof(PMIS.Models.User.Id), nameof(PMIS.Models.User.AssignmentLabel));
        }
        return View(new ProjectDecisionPage(project, requests,
            (CanSubmitDecision(project) || project.ProjectStatus == Project.DeferredStatus) && hasApprovedSponsor,
            false, issues, risks,
            IsOverdueForExtension(project) && requests.All(item => item.Kind != ProjectDecisionKind.Extension ||
                item.Status != ProjectDecision.Submitted), history));
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> SubmitDecision(int id, ProjectDecisionKind? kind, string? evidence,
        DateOnly? proposedEndDate, int? extensionSponsorId)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var project = await ManagedDecisionProjects(account).SingleOrDefaultAsync(item => item.ProjectID == id);
        if (project is null) return NotFound();
        evidence = evidence?.Trim();
        if (!ModelState.IsValid || kind is not { } requestKind || !Enum.IsDefined(requestKind) ||
            requestKind is ProjectDecisionKind.Deferral or ProjectDecisionKind.TaskDeferral or ProjectDecisionKind.MilestoneDeferral or ProjectDecisionKind.Resumption ||
            evidence is not { Length: > 0 and <= 4000 })
            return DecisionResult(id, "Choose a request type and enter up to 4,000 characters of details or evidence.", error: true);
        if (!CanReviewDecision(project, requestKind))
            return Conflict("The current project status does not allow this request.");
        if (await db.ProjectDecisions.AnyAsync(request => request.ProjectId == id &&
            request.Kind == requestKind && request.Status == ProjectDecision.Submitted))
            return DecisionResult(id, "A request of this type is already awaiting the sponsor's decision.", error: true);
        var charter = await db.ProjectCharters.AsNoTracking().SingleOrDefaultAsync(item => item.ProjectId == id);
        if (charter is null && requestKind == ProjectDecisionKind.Extension)
        {
            if (!await CharterSponsors(project, account).AnyAsync(item => item.Id == extensionSponsorId))
                return DecisionResult(id, "Choose a Project Sponsor to review this extension.", error: true);
        }
        else if (charter?.Status != ProjectCharter.Approved || charter.SponsorId == null || charter.SponsorId == account)
            return DecisionResult(id, "An approved charter with a separate sponsor is required.", error: true);
        if (requestKind == ProjectDecisionKind.Closeout && !await ProjectTasksComplete(id))
            return DecisionResult(id, "Complete every project task before submitting closeout.", error: true);
        var previousEndDate = DateOnly.FromDateTime(project.EndDate);
        if (requestKind == ProjectDecisionKind.Extension &&
            (!IsOverdueForExtension(project) || proposedEndDate is not { } proposed ||
                proposed <= previousEndDate || proposed <= TodayInJamaica()))
            return DecisionResult(id, "For an overdue project, choose a proposed end date after today and after the current end date.", error: true);

        db.ProjectDecisions.Add(new ProjectDecision
        {
            ProjectId = id, Kind = requestKind, Evidence = evidence,
            SubmittedById = account, SubmittedAt = DateTime.UtcNow,
            PreviousEndDate = requestKind == ProjectDecisionKind.Extension ? previousEndDate : null,
            ProposedEndDate = requestKind == ProjectDecisionKind.Extension ? proposedEndDate : null,
            ExtensionSponsorId = requestKind == ProjectDecisionKind.Extension && charter is null ? extensionSponsorId : null
        });
        project.Version = Guid.NewGuid();
        return await SaveDecision(id, "Submitted for sponsor review.");
    }

    [HttpPost, SponsorAccess, Authorize(Roles = Role.ProjectSponsor)]
    public async Task<IActionResult> RecordProjectDecision(int id, Guid version, string? decision, string? reason)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var request = await access.SponsorDecisions(account).Include(item => item.Project).SingleOrDefaultAsync(item => item.Id == id);
        if (request is null) return NotFound();
        if (request.Status != ProjectDecision.Submitted || request.Version != version || !CanReviewDecision(request.Project, request.Kind))
            return Conflict("The request or project changed. Reopen the project report before deciding.");
        reason = reason?.Trim();
        var extension = request.Kind == ProjectDecisionKind.Extension;
        var validDecision = decision switch
        {
            ProjectDecision.Approved => request.Kind != ProjectDecisionKind.Cancellation,
            ProjectDecision.Rejected => true,
            ProjectDecision.Cancelled => extension || request.Kind == ProjectDecisionKind.Cancellation,
            _ => false
        };
        if (!validDecision ||
            reason is not { Length: > 0 and <= 1000 })
            return DecisionResult(request.ProjectId, "Enter a decision reason up to 1,000 characters.", error: true);
        if (request.Kind == ProjectDecisionKind.Closeout && decision == ProjectDecision.Approved &&
            !await ProjectTasksComplete(request.ProjectId))
            return DecisionResult(request.ProjectId, "Complete every project task before approving closeout.", error: true);
        if (request.Kind == ProjectDecisionKind.Closeout && decision == ProjectDecision.Approved &&
            await db.ProjectDecisions.AnyAsync(item => item.ProjectId == request.ProjectId &&
                (item.Kind != ProjectDecisionKind.Closeout && item.Status == ProjectDecision.Submitted ||
                 (item.Kind == ProjectDecisionKind.TaskDeferral || item.Kind == ProjectDecisionKind.MilestoneDeferral) &&
                 item.Status == ProjectDecision.Approved && item.ResolvedAt == null)))
            return DecisionResult(request.ProjectId, "Resolve pending requests and deferred work before approving closeout.", error: true);

        if (request.IsDeferral && decision == ProjectDecision.Approved &&
            await ApplyDeferral(request, account, reason) is { } deferralError)
            return DecisionResult(request.ProjectId, deferralError, error: true);

        if (request.Kind == ProjectDecisionKind.Resumption && decision == ProjectDecision.Approved)
        {
            var current = DeferralsFor(request.ProjectId, ProjectDecisionKind.Deferral, 0);
            if (request.ProposedResumeDate is not DateOnly resume || resume < TodayInJamaica() ||
                resume < DateOnly.FromDateTime(request.Project.StartDate) || resume > DateOnly.FromDateTime(request.Project.EndDate) ||
                !await current.AnyAsync(item => item.Id == request.TargetId && item.Status == ProjectDecision.Approved && item.ResolvedAt == null) ||
                await current.AnyAsync(item => item.Status == ProjectDecision.Submitted))
                return DecisionResult(request.ProjectId, "The deferral or proposed date changed. Review the schedule before approving resumption.", error: true);
        }

        if (extension && decision == ProjectDecision.Approved)
        {
            if (request.ProposedEndDate is not { } newEnd || newEnd <= TodayInJamaica() ||
                request.PreviousEndDate != DateOnly.FromDateTime(request.Project.EndDate))
                return DecisionResult(request.ProjectId, "The proposed date has passed or the project dates changed. Reject this request so the manager can submit a new one.", error: true);
            RecordProjectDates(request.Project, request.Project.StartDate, newEnd.ToDateTime(TimeOnly.MinValue), account, reason);
            request.Project.EndDate = newEnd.ToDateTime(TimeOnly.MinValue);
            if (request.Project.ProjectStatus == "Delayed")
                request.Project.ProjectStatus = DateOnly.FromDateTime(request.Project.StartDate) > TodayInJamaica() ? "Upcoming" : "Active";
        }

        request.Status = decision!;
        request.DecisionReason = reason;
        request.DecidedAt = DateTime.UtcNow;
        request.DecidedById = account;
        request.Version = Guid.NewGuid();
        request.Project.Version = Guid.NewGuid();
        if (request.Kind == ProjectDecisionKind.Closeout && decision == ProjectDecision.Approved)
            request.Project.ProjectStatus = "Completed";
        if (decision == ProjectDecision.Cancelled)
            return await CancelProject(request, account, reason);
        return await SaveDecision(request.ProjectId, "Sponsor decision recorded.", request.Id);
    }

    private static DateOnly TodayInJamaica() => DateOnly.FromDateTime(JamaicaTime.FromUtc(DateTime.UtcNow).Date);

    private static bool IsOverdueForExtension(Project project) =>
        CanSubmitDecision(project) && DateOnly.FromDateTime(project.EndDate) < TodayInJamaica();

    private void RecordProjectDates(Project project, DateTime start, DateTime end, int changedBy, string reason)
    {
        if (start.Date == project.StartDate.Date && end.Date == project.EndDate.Date) return;
        db.ProjectDateChanges.Add(new ProjectDateChange
        {
            ProjectId = project.ProjectID, PreviousStartDate = DateOnly.FromDateTime(project.StartDate),
            PreviousEndDate = DateOnly.FromDateTime(project.EndDate), StartDate = DateOnly.FromDateTime(start),
            EndDate = DateOnly.FromDateTime(end), ChangedAt = DateTime.UtcNow, ChangedById = changedBy, Reason = reason
        });
    }

    private async Task<IActionResult> CancelProject(ProjectDecision request, int account, string reason)
    {
        var id = request.ProjectId;
        var now = request.DecidedAt!.Value;
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            request.Project.ProjectStatus = Project.CancelledStatus;
            await db.SaveChangesAsync();
            await db.Tasks.IgnoreQueryFilters().Where(task => task.ProjectId == id)
                .ExecuteUpdateAsync(update => update.SetProperty(task => task.Status, ProjectTask.CancelledStatus)
                    .SetProperty(task => task.Version, task => Guid.NewGuid()));
            await db.ProjectDecisions.Where(item => item.ProjectId == id && item.Status == ProjectDecision.Submitted)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, ProjectDecision.Cancelled)
                    .SetProperty(item => item.DecisionReason, reason).SetProperty(item => item.DecidedAt, now)
                    .SetProperty(item => item.DecidedById, account).SetProperty(item => item.Version, item => Guid.NewGuid()));
            await db.ProjectDecisions.Where(item => item.ProjectId == id && item.Status == ProjectDecision.Approved &&
                item.ResolvedAt == null && (item.Kind == ProjectDecisionKind.Deferral ||
                    item.Kind == ProjectDecisionKind.TaskDeferral || item.Kind == ProjectDecisionKind.MilestoneDeferral ||
                    item.Kind == ProjectDecisionKind.Resumption))
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Resolution, ProjectDecision.Cancelled)
                    .SetProperty(item => item.ResolvedAt, now).SetProperty(item => item.ResolvedById, account)
                    .SetProperty(item => item.ResolutionReason, reason).SetProperty(item => item.Version, item => Guid.NewGuid()));
            await db.Milestones.Where(item => item.ProjectId == id && item.WorkStatus == Project.DeferredStatus)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.WorkStatus, ProjectDecision.Cancelled)
                    .SetProperty(item => item.Version, item => Guid.NewGuid()));
            await db.MilestoneDateRequests.Where(item => item.Status == ProjectDecision.Submitted &&
                db.Milestones.Any(milestone => milestone.Id == item.MilestoneId && milestone.ProjectId == id))
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, ProjectDecision.Cancelled)
                    .SetProperty(item => item.DecisionReason, reason).SetProperty(item => item.DecidedAt, now)
                    .SetProperty(item => item.DecidedById, account).SetProperty(item => item.Version, item => Guid.NewGuid()));

            var allocations = await db.ResourceRequests.AsNoTracking().Where(item => item.ProjectId == id &&
                (item.Status == ResourceRequestStatus.Pending || item.Status == ResourceRequestStatus.Approved ||
                    item.Status == ResourceRequestStatus.Issued)).OrderBy(item => item.Id).ToListAsync();
            foreach (var allocation in allocations)
            {
                var changed = await db.ResourceRequests.Where(item => item.Id == allocation.Id && item.Status == allocation.Status)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, ResourceRequestStatus.Cancelled)
                        .SetProperty(item => item.UpdatedAt, now));
                if (changed != 1) return Conflict("A resource allocation changed. Refresh the project and try again.");
                if (allocation.Status == ResourceRequestStatus.Pending) continue;

                var stock = db.InventoryResources.Where(item => item.Id == allocation.ResourceId);
                var quantity = allocation.Quantity;
                var adjusted = allocation.Status == ResourceRequestStatus.Approved
                    ? await stock.Where(item => item.Allocated >= quantity).ExecuteUpdateAsync(update =>
                        update.SetProperty(item => item.Allocated, item => item.Allocated - quantity))
                    : await stock.Where(item => item.InUse >= quantity).ExecuteUpdateAsync(update =>
                        update.SetProperty(item => item.InUse, item => item.InUse - quantity));
                if (adjusted != 1) return Conflict("Stock totals changed. Review the inventory and try again.");
                db.StockMovements.Add(new StockMovement
                {
                    ResourceId = allocation.ResourceId, RequestId = allocation.Id, Quantity = quantity,
                    Type = allocation.Status == ResourceRequestStatus.Approved ? StockMovementType.Release : StockMovementType.Return,
                    RecordedAt = now, Note = "Project cancelled by sponsor."
                });
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The project changed. Refresh it before continuing.");
        }
        return DecisionResult(id, "Project cancelled. Tasks and resource allocations have been updated.");
    }

    private IQueryable<Project> ManagedDecisionProjects(int account) =>
        Role.DepartmentManagers.Split(',').Any(User.IsInRole)
            ? access.For(User).Where(project => project.ManagerID == account)
            : db.Projects.Where(project => false);

    private static bool CanSubmitDecision(Project project) => project.ProjectStatus is "Upcoming" or "Active" or "Delayed";

    private static bool CanReviewDecision(Project project, ProjectDecisionKind kind) =>
        kind == ProjectDecisionKind.Resumption ? project.ProjectStatus == Project.DeferredStatus :
        CanSubmitDecision(project) || (project.ProjectStatus == Project.DeferredStatus &&
            kind is ProjectDecisionKind.Cancellation or ProjectDecisionKind.Deferral);

    private Task<bool> ProjectTasksComplete(int id) =>
        db.Projects.AnyAsync(project => project.ProjectID == id &&
            project.Tasks.Any(task => task.Status == ProjectTask.CompletedStatus) &&
            project.Tasks.All(task => task.Status == ProjectTask.CompletedStatus || task.Status == ProjectTask.CancelledStatus));

    private async Task<IActionResult> SaveDecision(int projectId, string notice, int? requestId = null)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The project changed. Refresh it before continuing."); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Conflict("A request of this type is already awaiting review. Refresh the project.");
        }
        return DecisionResult(projectId, notice, requestId: requestId);
    }

    private IActionResult DecisionResult(int projectId, string message, bool error = false, int? requestId = null)
    {
        TempData[error ? "Error" : "Notice"] = message;
        return RedirectToAction(nameof(Decisions), null, new { id = projectId, requestId },
            requestId is int selected ? $"request-{selected}" : null);
    }
}
