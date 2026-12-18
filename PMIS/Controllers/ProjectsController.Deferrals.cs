using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class ProjectsController
{
    private sealed record DeferralTarget(Project Project, ProjectTask? Task, ProjectMilestone? Milestone)
    {
        public string Name => Task?.Subject ?? Milestone?.Title ?? Project.ProjectName;
        public Guid? Version => Task?.Version ?? Milestone?.Version;
        public DateOnly End => Milestone?.TargetDate ?? DateOnly.FromDateTime(Task?.EndDate ?? Project.EndDate);
        public bool IsProject => Task is null && Milestone is null;
        public IReadOnlyList<ProjectTask> LinkedTasks => Milestone is null ? [] :
            Project.Tasks.Where(task => task.MilestoneId == Milestone.Id && task.Status != ProjectTask.CancelledStatus).ToList();
        public string Status(DateOnly today) => Task?.Status ?? Milestone?.StatusOn(today, LinkedTasks) ?? Project.ProjectStatus;
        public bool IsDeferred => Status(TodayInJamaica()) == Project.DeferredStatus;
        public bool HasDeferrableStatus => Status(TodayInJamaica()) is not ("Completed" or "Cancelled" or "Deferred");
        public bool CanDefer => CanSubmitDecision(Project) && HasDeferrableStatus;
        public bool CanRevise => IsDeferred && (IsProject || CanSubmitDecision(Project));
        public string ScheduleContext => Task is { MilestoneId: int milestoneId } &&
            Project.Milestones.FirstOrDefault(milestone => milestone.Id == milestoneId) is { } parent
                ? $"Linked milestone {parent.Title} is due {parent.TargetDate:dd MMM yyyy}. Project ends {Project.EndDate:dd MMM yyyy}."
                : Milestone is not null
                    ? $"{LinkedTasks.Count} linked tasks. Project ends {Project.EndDate:dd MMM yyyy}."
                    : $"Project ends {Project.EndDate:dd MMM yyyy}.";
    }

    [HttpGet, Authorize(Roles = Role.ProjectRoles)]
    public async Task<IActionResult> Defer(int id, int? taskId, int? milestoneId, int? deferralId)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var target = await VisibleDeferralTarget(id, taskId, milestoneId, account);
        if (target is null) return NotFound();
        return await ShowDeferral(target, DeferralKind(taskId, milestoneId), taskId ?? milestoneId ?? 0, account, deferralId);
    }

    private async Task<IActionResult> ShowDeferral(DeferralTarget target, ProjectDecisionKind kind, int targetId, int account,
        int? deferralId = null)
    {
        var id = target.Project.ProjectID;
        var history = await DeferralsFor(id, kind, targetId).AsNoTracking()
            .OrderByDescending(item => item.Id).ToListAsync();
        if (deferralId.HasValue && !history.Any(item => item.Id == deferralId)) return NotFound();
        var active = history.Any(item => item.Status == ProjectDecision.Approved && item.ResolvedAt is null);
        var canSubmit = (target.CanDefer || target.CanRevise && active) && history.All(item => item.Status != ProjectDecision.Submitted);
        var priorResume = history.FirstOrDefault(item => item.Status == ProjectDecision.Approved &&
            item.ResolvedAt is null)?.ProposedResumeDate;
        var dateFloor = target.IsProject ? priorResume ?? DateOnly.FromDateTime(target.Project.StartDate) : target.End;
        var today = TodayInJamaica();
        ViewData["EarliestDeferralDate"] = (dateFloor > today ? dateFloor : today).AddDays(1);
        if (target.IsProject)
        {
            ViewData["DeferralProjectName"] = target.Project.ProjectName;
            var openDeferral = history.FirstOrDefault(item => item.Status == ProjectDecision.Approved && item.ResolvedAt is null);
            if (openDeferral is not null)
                ViewData["ProjectResumption"] = await Resumptions(id, openDeferral.Id).AsNoTracking()
                    .OrderByDescending(item => item.Id).FirstOrDefaultAsync();
            ViewData["DeferralSponsor"] = await (
                from charter in db.ProjectCharters
                join sponsor in db.Users on charter.SponsorId equals (int?)sponsor.Id
                where charter.ProjectId == id && charter.Status == ProjectCharter.Approved &&
                    charter.SponsorId != target.Project.ManagerID
                select sponsor.FullName ?? sponsor.UserName).SingleOrDefaultAsync();
        }
        ViewData["DecisionParticipants"] = await DecisionParticipants(history);
        return View(nameof(Defer), new DeferralPage(target.Project, kind, targetId, target.Name,
            target.Status(today), target.End, target.ScheduleContext, canSubmit,
            IsDeferralManager(target.Project, account) && target.IsDeferred, history));
    }

    [HttpPost, Authorize(Roles = Role.ProjectRoles)]
    public async Task<IActionResult> SubmitDeferral(int id, int? taskId, int? milestoneId, string? reason,
        DateOnly? proposedDate, DateOnly? proposedProjectEnd, DateOnly? reviewDate, string? scheduleImpact)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var target = await VisibleDeferralTarget(id, taskId, milestoneId, account);
        if (target is null) return NotFound();
        var kind = DeferralKind(taskId, milestoneId);
        var targetId = taskId ?? milestoneId ?? 0;
        Task<IActionResult> Error(string message)
        {
            ModelState.AddModelError("", message);
            return ShowDeferral(target, kind, targetId, account);
        }

        var today = TodayInJamaica();
        reason = reason?.Trim();
        scheduleImpact = scheduleImpact?.Trim();
        var existing = target.CanRevise
            ? await DeferralsFor(id, kind, targetId).SingleOrDefaultAsync(item =>
                item.Status == ProjectDecision.Approved && item.ResolvedAt == null)
            : null;
        if (!target.CanDefer && existing is null) return Conflict("This work is unavailable for deferral.");
        var project = target.Project;
        var start = DateOnly.FromDateTime(project.StartDate);
        var dateFloor = target.IsProject ? existing?.ProposedResumeDate ?? start : target.End;
        var earliest = (dateFloor > today ? dateFloor : today).AddDays(1);
        if (reason is not { Length: > 0 and <= 1000 })
            ModelState.AddModelError(nameof(reason), "Enter a reason of up to 1,000 characters.");
        if (proposedDate is null || proposedDate < earliest)
            ModelState.AddModelError(nameof(proposedDate), $"Choose {earliest:dd MMM yyyy} or a later date.");
        if (reviewDate is null || reviewDate < today || reviewDate > proposedDate)
            ModelState.AddModelError(nameof(reviewDate), "Choose a review date from today through the proposed date.");
        if (scheduleImpact is not { Length: > 0 and <= 1000 })
            ModelState.AddModelError(nameof(scheduleImpact), "Describe the schedule impact in up to 1,000 characters.");
        var selectedEnd = target.IsProject ? proposedProjectEnd ?? target.End : proposedDate;
        if (target.IsProject && (selectedEnd < proposedDate || selectedEnd < target.End))
            ModelState.AddModelError(nameof(proposedProjectEnd), "Enter an end date on or after both the proposed date and the current project end.");
        if (!ModelState.IsValid) return await ShowDeferral(target, kind, targetId, account);
        var newDate = proposedDate!.Value;
        var newEnd = selectedEnd!.Value;
        if (await DeferralsFor(id, kind, targetId).AnyAsync(item => item.Status == ProjectDecision.Submitted))
            return await Error("A deferral request is already awaiting review.");

        var needsSponsor = target.IsProject;
        if (needsSponsor && !await db.ProjectCharters.AnyAsync(charter => charter.ProjectId == id &&
            charter.Status == ProjectCharter.Approved && charter.SponsorId != null &&
            charter.SponsorId != project.ManagerID && charter.SponsorId != account))
            return await Error("This deferral requires an approved charter with a separate Project Sponsor.");

        var request = new ProjectDecision
        {
            ProjectId = id, Kind = kind, TargetId = targetId, TargetName = target.Name, TargetVersion = target.Version,
            ManagerReview = !needsSponsor, PreviousStatus = existing?.PreviousStatus ?? target.Status(today),
            RevisesDeferralId = existing?.Id, Evidence = reason!, ScheduleImpact = scheduleImpact,
            ReviewDate = reviewDate, ProposedResumeDate = target.IsProject ? newDate : null,
            PreviousStartDate = target.IsProject ? start : null, PreviousEndDate = target.End,
            ProposedEndDate = newEnd, WasOverdue = target.End < today || existing?.WasOverdue == true,
            SubmittedAt = DateTime.UtcNow, SubmittedById = account
        };
        db.ProjectDecisions.Add(request);
        project.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The project changed. Reopen it before submitting."); }
        catch (DbUpdateException error) when (error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        { return await Error("A deferral request is already awaiting review."); }
        TempData["Notice"] = needsSponsor ? "Deferral sent to the Project Sponsor." : "Deferral sent to the Project Manager.";
        return RedirectToAction(nameof(Defer), null, new { id, taskId, milestoneId, deferralId = request.Id }, $"deferral-{request.Id}");
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> ReviewWorkDeferral(int id, Guid version, string? decision, string? reason)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var request = await db.ProjectDecisions.Include(item => item.Project).SingleOrDefaultAsync(item =>
            item.Id == id && item.ManagerReview && item.Project.ManagerID == account &&
            (item.Kind == ProjectDecisionKind.TaskDeferral || item.Kind == ProjectDecisionKind.MilestoneDeferral));
        if (request is null || !IsDeferralManager(request.Project, account)) return NotFound();
        reason = reason?.Trim();
        if (request.Status != ProjectDecision.Submitted || request.Version != version ||
            !(CanSubmitDecision(request.Project) || request.Project.ProjectStatus == Project.DeferredStatus))
            return Conflict("The request or project changed. Reopen it before deciding.");
        if (reason is not { Length: > 0 and <= 1000 } || decision is not (ProjectDecision.Approved or ProjectDecision.Rejected))
            return DecisionResult(request.ProjectId, "Choose a decision and enter a reason.", error: true, requestId: request.Id);
        if (decision == ProjectDecision.Approved && await ApplyDeferral(request, account, reason) is { } error)
            return DecisionResult(request.ProjectId, error, error: true, requestId: request.Id);
        SetDeferralDecision(request, decision, account, reason);
        return await SaveDecision(request.ProjectId, "Deferral decision recorded.", request.Id);
    }

    [HttpPost, SponsorAccess, Authorize(Roles = Role.DepartmentManagers + "," + Role.ProjectSponsor)]
    public async Task<IActionResult> ResolveDeferral(int id, Guid version, string? outcome, string? reason)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var request = await db.ProjectDecisions.Include(item => item.Project).SingleOrDefaultAsync(item => item.Id == id);
        if (request is null || !request.IsDeferral || request.Status != ProjectDecision.Approved || request.ResolvedAt.HasValue)
            return NotFound();
        var sponsor = User.IsInRole(Role.ProjectSponsor);
        var allowed = sponsor
            ? outcome == ProjectDecision.Cancelled && request.Kind != ProjectDecisionKind.Deferral &&
                await access.SponsorDecisions(account).AnyAsync(item => item.Id == id)
            : IsDeferralManager(request.Project, account) &&
                (outcome == "Resumed" || outcome == ProjectDecision.Cancelled && request.ManagerReview);
        if (!allowed) return Forbid();
        reason = reason?.Trim();
        if (request.Version != version || reason is not { Length: > 0 and <= 1000 })
            return Conflict("Enter a reason and use the current deferral record.");
        if (await DeferralsFor(request.ProjectId, request.Kind, request.TargetId)
            .AnyAsync(item => item.Status == ProjectDecision.Submitted))
            return DecisionResult(request.ProjectId, "Decide the pending revision before resolving this deferral.", error: true);
        ProjectDecision? resumption = null;
        if (request.Kind == ProjectDecisionKind.Deferral)
        {
            resumption = await Resumptions(request.ProjectId, request.Id)
                .SingleOrDefaultAsync(item => item.Status == ProjectDecision.Approved && item.ResolvedAt == null);
            if (resumption?.ProposedResumeDate is not DateOnly approvedDate || approvedDate > TodayInJamaica())
                return DecisionResult(request.ProjectId, "Sponsor approval and the approved resumption date are required before work can resume.", error: true);
        }
        var target = await LoadDeferralTarget(request.Project, request.Kind, request.TargetId);
        if (target is null || !target.IsDeferred || !target.IsProject && !CanSubmitDecision(target.Project))
            return Conflict("The deferred work or its project changed.");
        if (target.Task is { } task)
        {
            task.Status = outcome == ProjectDecision.Cancelled ? ProjectTask.CancelledStatus : request.PreviousStatus ?? "Not Started";
            task.Version = Guid.NewGuid();
        }
        else if (target.Milestone is { } milestone)
        {
            milestone.WorkStatus = outcome == ProjectDecision.Cancelled ? ProjectDecision.Cancelled : null;
            milestone.Version = Guid.NewGuid();
        }
        else
        {
            target.Project.ProjectStatus = "Active";
            resumption!.Resolution = "Resumed";
            resumption.ResolutionReason = reason;
            resumption.ResolvedById = account;
            resumption.ResolvedAt = DateTime.UtcNow;
            resumption.Version = Guid.NewGuid();
        }
        request.Resolution = outcome;
        request.ResolutionReason = reason;
        request.ResolvedById = account;
        request.ResolvedAt = DateTime.UtcNow;
        request.Version = Guid.NewGuid();
        request.Project.Version = Guid.NewGuid();
        return await SaveDecision(request.ProjectId, outcome == "Resumed" ? "Deferred work resumed." : "Deferred work cancelled.");
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> RequestProjectResumption(int id, Guid version,
        [ModelBinder(BinderType = typeof(ProjectDateBinder))] DateOnly? resumeDate, string? reason)
    {
        if (!int.TryParse(users.GetUserId(User), out var account)) return Forbid();
        var deferral = await db.ProjectDecisions.Include(item => item.Project).SingleOrDefaultAsync(item =>
            item.Id == id && item.Kind == ProjectDecisionKind.Deferral && item.Status == ProjectDecision.Approved &&
            item.ResolvedAt == null && item.Project.ProjectStatus == Project.DeferredStatus && item.Project.ManagerID == account);
        if (deferral is null || !IsDeferralManager(deferral.Project, account)) return NotFound();
        if (deferral.Version != version) return Conflict("The deferral changed. Reopen it before requesting resumption.");
        var project = deferral.Project;
        reason = reason?.Trim();
        if (ModelState.TryGetValue(nameof(resumeDate), out var dateState) && dateState.Errors.Count > 0)
            return DecisionResult(project.ProjectID, "Enter the resumption date in DD/MM/YYYY format.", error: true);
        if (!ModelState.IsValid || resumeDate is not DateOnly date || date < TodayInJamaica() ||
            date < DateOnly.FromDateTime(project.StartDate) || date > DateOnly.FromDateTime(project.EndDate) ||
            reason is not { Length: > 0 and <= 1000 })
            return DecisionResult(project.ProjectID, "Enter a reason and a resumption date within the project schedule, on or after today.", error: true);
        if (!await db.ProjectCharters.AnyAsync(item => item.ProjectId == project.ProjectID &&
            item.Status == ProjectCharter.Approved && item.SponsorId != null && item.SponsorId != account))
            return DecisionResult(project.ProjectID, "An approved charter with a separate Project Sponsor is required.", error: true);
        if (await Resumptions(project.ProjectID, id).AnyAsync(item =>
            item.Status == ProjectDecision.Submitted || item.Status == ProjectDecision.Approved))
            return DecisionResult(project.ProjectID, "This deferral already has a pending or approved resumption request.", error: true);
        if (await DeferralsFor(project.ProjectID, ProjectDecisionKind.Deferral, 0)
            .AnyAsync(item => item.Status == ProjectDecision.Submitted))
            return DecisionResult(project.ProjectID, "Decide the pending deferral revision before requesting resumption.", error: true);
        db.ProjectDecisions.Add(new ProjectDecision
        {
            ProjectId = project.ProjectID, Kind = ProjectDecisionKind.Resumption, TargetId = id,
            TargetName = project.ProjectName, Evidence = reason, ProposedResumeDate = date,
            SubmittedAt = DateTime.UtcNow, SubmittedById = account
        });
        project.Version = Guid.NewGuid();
        return await SaveDecision(project.ProjectID, "Resumption request sent to the Project Sponsor.");
    }

    private IQueryable<ProjectDecision> Resumptions(int projectId, int deferralId) =>
        db.ProjectDecisions.Where(item => item.ProjectId == projectId && item.Kind == ProjectDecisionKind.Resumption &&
            item.TargetId == deferralId);

    private async Task<string?> ApplyDeferral(ProjectDecision request, int account, string reason)
    {
        var target = await LoadDeferralTarget(request.Project, request.Kind, request.TargetId);
        var previous = request.RevisesDeferralId is int priorId
            ? await DeferralsFor(request.ProjectId, request.Kind, request.TargetId).SingleOrDefaultAsync(item =>
                item.Id == priorId && item.Status == ProjectDecision.Approved && item.ResolvedAt == null)
            : null;
        var canReviewPausedWork = request.ManagerReview && request.Project.ProjectStatus == Project.DeferredStatus;
        if (target is null || (request.RevisesDeferralId.HasValue
                ? previous is null || !(target.CanRevise || canReviewPausedWork && target.IsDeferred)
                : !(target.CanDefer || canReviewPausedWork && target.HasDeferrableStatus)))
            return "The work is no longer available for deferral.";
        if (request.ProposedEndDate is not { } newEnd || request.ReviewDate is not { } review ||
            target.Version != request.TargetVersion || target.End != request.PreviousEndDate ||
            previous is null && target.Status(TodayInJamaica()) != request.PreviousStatus && target.Milestone is null ||
            newEnd <= TodayInJamaica() || review < TodayInJamaica())
            return "The schedule, work, or approval requirements changed. Reject this request and submit a new one.";

        request.WasOverdue |= target.End < TodayInJamaica();
        if (target.Task is { } task)
        {
            task.EndDate = newEnd.ToDateTime(TimeOnly.MinValue);
            task.Status = ProjectTask.DeferredStatus;
            task.Version = Guid.NewGuid();
        }
        else if (target.Milestone is { } milestone)
        {
            milestone.TargetDate = newEnd;
            milestone.WorkStatus = Project.DeferredStatus;
            milestone.Version = Guid.NewGuid();
        }
        else
        {
            var project = target.Project;
            if (request.ProposedResumeDate is not { } resume || resume <= TodayInJamaica() ||
                request.PreviousStartDate != DateOnly.FromDateTime(project.StartDate))
                return "The proposed start or resume date has passed, or the project start date changed.";
            var start = request.PreviousStatus == "Upcoming" ? resume.ToDateTime(TimeOnly.MinValue) : project.StartDate;
            var end = newEnd.ToDateTime(TimeOnly.MinValue);
            RecordProjectDates(project, start, end, account, reason);
            project.StartDate = start;
            project.EndDate = end;
            project.ProjectStatus = Project.DeferredStatus;
        }
        if (previous is not null)
        {
            var obsoleteResumptions = await Resumptions(request.ProjectId, previous.Id)
                .Where(item => item.Status == ProjectDecision.Submitted || item.Status == ProjectDecision.Approved).ToListAsync();
            foreach (var obsolete in obsoleteResumptions)
            {
                obsolete.Status = obsolete.Status == ProjectDecision.Submitted ? ProjectDecision.Cancelled : obsolete.Status;
                obsolete.Resolution = "Superseded";
                obsolete.ResolutionReason = "The Project Sponsor approved a revised deferral.";
                obsolete.ResolvedAt = DateTime.UtcNow;
                obsolete.ResolvedById = account;
                obsolete.Version = Guid.NewGuid();
            }
            previous.Resolution = "Superseded";
            previous.ResolutionReason = "A revised deferral was approved.";
            previous.ResolvedAt = DateTime.UtcNow;
            previous.ResolvedById = account;
            previous.Version = Guid.NewGuid();
        }
        return null;
    }

    private static void SetDeferralDecision(ProjectDecision request, string status, int account, string reason)
    {
        request.Status = status;
        request.DecidedAt = DateTime.UtcNow;
        request.DecidedById = account;
        request.DecisionReason = reason;
        request.Version = Guid.NewGuid();
        request.Project.Version = Guid.NewGuid();
    }

    private async Task<DeferralTarget?> VisibleDeferralTarget(int id, int? taskId, int? milestoneId, int account)
    {
        if (taskId.HasValue && milestoneId.HasValue) return null;
        var project = await access.For(User).SingleOrDefaultAsync(item => item.ProjectID == id);
        if (project is null) return null;
        if (!IsDeferralManager(project, account))
        {
            if (!Role.IsTaskContributor(User) || taskId is null && milestoneId is null) return null;
            if (taskId is int task && !await db.Tasks.AnyAsync(item => item.ProjectId == id && item.Id == task &&
                (item.AssigneeId == account || item.AdditionalAssignees.Any(assignee => assignee.UserId == account)))) return null;
            if (milestoneId is int milestone && !await access.ReportingMilestones(id, account).AnyAsync(item => item.Id == milestone)) return null;
        }
        return await LoadDeferralTarget(project, DeferralKind(taskId, milestoneId), taskId ?? milestoneId ?? 0);
    }

    private async Task<DeferralTarget?> LoadDeferralTarget(Project project, ProjectDecisionKind kind, int targetId)
    {
        if (kind == ProjectDecisionKind.Deferral) return new(project, null, null);
        await db.Entry(project).Collection(item => item.Milestones).LoadAsync();
        if (kind == ProjectDecisionKind.TaskDeferral)
        {
            var task = await db.Tasks.SingleOrDefaultAsync(item => item.ProjectId == project.ProjectID && item.Id == targetId);
            return task is null ? null : new(project, task, null);
        }
        var milestone = project.Milestones.SingleOrDefault(item => item.Id == targetId);
        if (milestone is null) return null;
        await db.Entry(project).Collection(item => item.Tasks).LoadAsync();
        return new(project, null, milestone);
    }

    private bool IsDeferralManager(Project project, int account) =>
        project.ManagerID == account && Role.DepartmentManagers.Split(',').Any(User.IsInRole);

    private static ProjectDecisionKind DeferralKind(int? taskId, int? milestoneId) =>
        taskId.HasValue ? ProjectDecisionKind.TaskDeferral :
        milestoneId.HasValue ? ProjectDecisionKind.MilestoneDeferral : ProjectDecisionKind.Deferral;

    private IQueryable<ProjectDecision> DeferralsFor(int id, ProjectDecisionKind kind, int targetId) =>
        db.ProjectDecisions.Where(item => item.ProjectId == id && item.Kind == kind && item.TargetId == targetId);

    private async Task<Dictionary<int, string>> DecisionParticipants(IReadOnlyList<ProjectDecision> requests)
    {
        var ids = requests.SelectMany(item => new[] { item.SubmittedById, item.DecidedById ?? 0, item.ResolvedById ?? 0 })
            .Distinct().ToArray();
        return await db.Users.Where(user => ids.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.FullName ?? user.UserName ?? $"Account {user.Id}");
    }
}
