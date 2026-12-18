using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PMIS.Data;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class PortfolioController
{
    private IQueryable<ProjectRisk> VisibleRisks() =>
        db.ProjectRisks.Where(risk => access.For(User).Any(project => project.ProjectID == risk.ProjectId));

    public async Task<IActionResult> Risks(int? projectId, string? formation, RiskPriority? priority,
        RiskStatus? status, string? owner, string? search, string? view, int? likelihood, int? impact,
        bool allWeeklyRisks = false, int page = 1)
    {
        var projects = access.For(User);
        var legacy = view == "legacy";
        if (projectId.HasValue && !await projects.AnyAsync(project => project.ProjectID == projectId))
            return NotFound();
        var query = VisibleRisks().AsNoTracking();
        if (legacy) query = query.Where(risk => risk.SignalKey != null || risk.SourceModule == null);
        search = search?.Trim();
        var matrix = view == "matrix" && projectId.HasValue;
        var history = view == "history";
        var weekly = view == "weekly" || (allWeeklyRisks && !matrix && !history);
        if (!legacy && !history)
            query = query.Where(risk => risk.SignalKey == null && risk.SourceModule == "Manual");
        var reportingProjects = access.ReportingProjects(User);
        ViewData["CanRecordRisk"] = await reportingProjects.AnyAsync(project => !projectId.HasValue || project.ProjectID == projectId);
        ViewData["CanRecordRiskReview"] = projectId.HasValue && IssueReporterId is int reviewerId &&
            User.IsInRole(Role.Manager) && await reportingProjects.AnyAsync(project =>
                project.ProjectID == projectId && project.ManagerID == reviewerId);
        var cell = projectId.HasValue && !legacy && !matrix && !history && !weekly && likelihood is >= 1 and <= 5 && impact is >= 1 and <= 5;
        if (projectId.HasValue) query = query.Where(i => i.ProjectId == projectId);
        if (!string.IsNullOrWhiteSpace(formation)) query = query.Where(i => i.Project.Division == formation);
        var scope = projects.Where(project => (!projectId.HasValue || project.ProjectID == projectId) &&
            (string.IsNullOrWhiteSpace(formation) || project.Division == formation));
        var active = scope.Where(project => project.ProjectStatus == "Upcoming" ||
            project.ProjectStatus == "Active" || project.ProjectStatus == "Delayed");
        if (User.IsInRole(Role.Manager) && int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var managerId))
        {
            var today = JamaicaTime.FromUtc(DateTime.UtcNow).Date;
            ViewData["OverdueManagedProjects"] = await active.AsNoTracking()
                .Where(project => project.ManagerID == managerId && project.EndDate < today)
                .OrderBy(project => project.EndDate).ThenBy(project => project.ProjectCode).ToListAsync();
        }
        ViewData["LegacyRisks"] = legacy;
        var summaryRisks = legacy ? query : query.Where(risk => risk.SignalKey == null && risk.SourceModule == "Manual");
        var counts = await summaryRisks.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(),
            Resolved = group.Count(risk => risk.Status == RiskStatus.Closed),
            Unresolved = group.Count(risk => risk.Status != RiskStatus.Closed),
            High = group.Count(risk => risk.Likelihood * risk.ImpactScore >= 15 &&
                (risk.Status == RiskStatus.Open || risk.Status == RiskStatus.Monitoring)),
            Medium = group.Count(risk => risk.Likelihood * risk.ImpactScore >= 6 &&
                risk.Likelihood * risk.ImpactScore < 15 &&
                (risk.Status == RiskStatus.Open || risk.Status == RiskStatus.Monitoring)),
            Low = group.Count(risk => risk.Likelihood * risk.ImpactScore < 6 &&
                (risk.Status == RiskStatus.Open || risk.Status == RiskStatus.Monitoring))
        }).SingleOrDefaultAsync();
        ViewData["Projects"] = new SelectList(await projects.OrderBy(p => p.ProjectName).ToListAsync(),
            nameof(Project.ProjectID), nameof(Project.ProjectName), projectId);
        ViewData["Formations"] = new SelectList(await projects.Select(p => p.Division).Distinct().OrderBy(x => x).ToListAsync(), formation);
        ViewData["Owners"] = new SelectList(await query.Select(i => i.Owner).Distinct().OrderBy(x => x).ToListAsync(), owner);
        ViewData["Priority"] = priority?.ToString();
        ViewData["Status"] = status?.ToString();
        ViewData["Search"] = search;
        ViewData["Matrix"] = matrix;
        ViewData["RiskHistory"] = history;
        ViewData["WeeklyRiskHistory"] = weekly;
        ViewData["CellLikelihood"] = cell ? likelihood : null;
        ViewData["CellImpact"] = cell ? impact : null;
        ViewData["Filters"] = new Dictionary<string, string?> {
            ["projectId"] = projectId?.ToString(), ["formation"] = formation, ["priority"] = priority?.ToString(),
            ["status"] = status?.ToString(), ["owner"] = owner, ["search"] = search
        };
        if (priority.HasValue) query = query.Where(i =>
            (i.Likelihood * i.ImpactScore >= 15 ? RiskPriority.High :
                i.Likelihood * i.ImpactScore >= 6 ? RiskPriority.Medium : RiskPriority.Low) == priority);
        if (status.HasValue) query = query.Where(i => i.Status == status);
        if (!string.IsNullOrWhiteSpace(owner)) query = query.Where(i => i.Owner == owner);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(i => i.Title.Contains(search) || i.Description.Contains(search) ||
                i.Project.ProjectName.Contains(search));
        if (matrix || cell)
            query = query.Where(i => i.Status == RiskStatus.Open || i.Status == RiskStatus.Monitoring);
        if (cell)
            query = query.Where(i => i.Likelihood == likelihood && i.ImpactScore == impact);
        var registerTotal = !history && !weekly && !matrix ? await query.CountAsync() : 0;
        var registerPage = Math.Clamp(page, 1, Math.Max(1,
            (int)Math.Ceiling((double)registerTotal / RiskRegister.RegisterPageSize)));
        var ordered = query.Include(risk => risk.Project).OrderBy(risk => risk.Status >= RiskStatus.Materialized)
            .ThenByDescending(risk => risk.Likelihood * risk.ImpactScore).ThenBy(risk => risk.DueDate).ThenBy(risk => risk.Id);
        var rows = history || weekly ? [] : await (matrix ? ordered : ordered
            .Skip((registerPage - 1) * RiskRegister.RegisterPageSize).Take(RiskRegister.RegisterPageSize)).ToListAsync();
        var noteProjects = projects.Where(p => (!projectId.HasValue || p.ProjectID == projectId) &&
            (string.IsNullOrWhiteSpace(formation) || p.Division == formation));
        var weeklyNotes =
            from project in noteProjects
            from update in project.Updates
            where update.Risks != null && update.Risks.Trim() != ""
            orderby update.UpdatedOn descending, update.Id descending
            select new WeeklyRiskNote(project.ProjectID, project.ProjectName, update.UpdatedOn, update.Risks!);
        var historyQuery = from risk in query.Include(risk => risk.Project)
                           join update in db.RiskUpdates.AsNoTracking() on risk.Id equals update.ProjectRiskId
                           orderby update.PostedAt descending, update.Id descending
                           select new { Risk = risk, update.PostedAt, update.Author, update.Note };
        var historyTotal = history ? await historyQuery.CountAsync() : weekly ? await weeklyNotes.CountAsync() : 0;
        var lastPage = Math.Max(1, (int)Math.Ceiling((double)historyTotal / RiskRegister.HistoryPageSize));
        page = Math.Clamp(page, 1, lastPage);
        var changes = history
            ? await historyQuery.Skip((page - 1) * RiskRegister.HistoryPageSize).Take(RiskRegister.HistoryPageSize)
                .Select(item => new { item.Risk.Id, item.Risk.ReportedAt, item.Risk.Title,
                    item.Risk.Project.ProjectName, item.PostedAt, item.Author, item.Note }).ToListAsync()
            : [];
        var activity = changes.Select(item => new RiskHistoryEntry(item.Id, $"R-{item.ReportedAt:yyyy}-{item.Id:D3}",
            item.Title, item.ProjectName, item.PostedAt, item.Author, item.Note)).ToList();
        var notes = await (weekly
            ? weeklyNotes.Skip((page - 1) * RiskRegister.HistoryPageSize).Take(RiskRegister.HistoryPageSize)
            : weeklyNotes.Take(RiskRegister.WeeklyPreviewSize + 1)).ToListAsync();
        return View(new RiskRegister(rows, notes, activity, counts?.Total ?? 0, counts?.High ?? 0,
            counts?.Medium ?? 0, counts?.Low ?? 0, counts?.Resolved ?? 0, counts?.Unresolved ?? 0,
            page, historyTotal, registerPage, registerTotal));
    }


    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> RecordRiskReview(int projectId)
    {
        if (!User.IsInRole(Role.Manager) || IssueReporterId is not int accountId) return Forbid();
        var updated = await access.ReportingProjects(User)
            .Where(project => project.ProjectID == projectId && project.ManagerID == accountId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(project => project.LastRiskAssessmentAt, (DateTime?)DateTime.UtcNow));
        if (updated == 0) return NotFound();
        TempData["Notice"] = "Risk review recorded.";
        return RedirectToAction(nameof(Risks), new { projectId });
    }

    [HttpGet]
    public async Task<IActionResult> CreateRisk(int? projectId, int? taskId, int? milestoneId)
    {
        if (projectId is null) return await ChooseReportingProject(nameof(CreateRisk));
        if (IssueReporterId is not int accountId) return Forbid();
        var project = await access.ReportingProjects(User).AsNoTracking().SingleOrDefaultAsync(item => item.ProjectID == projectId);
        if (project is null) return NotFound();
        await ValidateReportingWork(project.ProjectID, accountId, taskId, milestoneId);
        if (!ModelState.IsValid) return NotFound();
        return await ShowRiskEntry(project, accountId, new RiskEntryForm { TaskId = taskId, MilestoneId = milestoneId });
    }

    [HttpPost]
    public async Task<IActionResult> CreateRisk(int projectId, RiskEntryForm form)
    {
        if (IssueReporterId is not int accountId) return Forbid();
        var project = await access.ReportingProjects(User).AsNoTracking().SingleOrDefaultAsync(item => item.ProjectID == projectId);
        if (project is null) return NotFound();
        if (form.Kind is not { } kind || !RiskEntryForm.Categories.Contains(kind))
            ModelState.AddModelError(nameof(form.Kind), "Choose a risk category.");
        await ValidateReportingWork(projectId, accountId, form.TaskId, form.MilestoneId);
        var owner = form.OwnerId.HasValue
            ? await RiskOwners(project).SingleOrDefaultAsync(user => user.Id == form.OwnerId)
            : null;
        if (form.OwnerId.HasValue && owner is null)
            ModelState.AddModelError(nameof(form.OwnerId), "Choose an owner from this project's formation.");
        if (!ModelState.IsValid) return await ShowRiskEntry(project, accountId, form);

        var now = DateTime.UtcNow;
        var risk = new ProjectRisk
        {
            ProjectId = projectId, Title = form.Title.Trim(), Description = form.Description.Trim(),
            SourceTaskId = form.TaskId, SourceMilestoneId = form.MilestoneId,
            SourceRecordId = form.TaskId ?? form.MilestoneId, Kind = form.Kind,
            OwnerId = owner?.Id, Owner = owner?.DisplayName ?? "", ActionPlan = form.ActionPlan?.Trim(),
            Likelihood = form.Likelihood!.Value, ImpactScore = form.ImpactScore!.Value,
            DueDate = form.DueDate!.Value.ToDateTime(TimeOnly.MinValue), ReportedAt = now,
            Status = RiskStatus.Open, SourceModule = "Manual"
        };
        risk.History.Add(new RiskUpdate { PostedAt = now, Author = User.Identity?.Name ?? "PMIS", Note = "Risk recorded." });
        db.ProjectRisks.Add(risk);
        await db.SaveChangesAsync();
        TempData["Notice"] = "Risk recorded.";
        return RedirectToAction(nameof(EditRisk), new { id = risk.Id });
    }

    private async Task<IActionResult> ShowRiskEntry(Project project, int accountId, RiskEntryForm form)
    {
        ViewData["Project"] = project;
        await LoadReportingWork(project.ProjectID, accountId);
        await LoadRiskOwners(project);
        return View("CreateRisk", form);
    }

    [HttpGet]
    public async Task<IActionResult> EditRisk(int? id)
    {
        if (id is null) return RedirectToAction(nameof(Risks));
        var risk = await VisibleRisks().AsNoTracking().Include(item => item.Project).Include(item => item.History)
            .SingleOrDefaultAsync(item => item.Id == id);
        if (risk is null) return NotFound();
        return await RiskReview(risk, new RiskReviewForm
        {
            OwnerId = risk.OwnerId, ActionPlan = risk.ActionPlan, Disposition = risk.Disposition,
            Status = risk.Status, LinkedIssueId = risk.LinkedIssueId, Version = risk.Version
        });
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> EditRisk(int id, RiskReviewForm form)
    {
        var risk = await VisibleRisks().Include(item => item.Project).SingleOrDefaultAsync(item => item.Id == id);
        if (risk is null) return NotFound();
        if (!CanReviewRisk(risk)) return Forbid();
        if (risk.Version != form.Version)
            return Conflict("This risk changed. Reopen it from the register before saving.");
        if (risk.SignalKey == null && form.Status is (RiskStatus.Closed or RiskStatus.Materialized) &&
            string.IsNullOrWhiteSpace(form.Comment))
            ModelState.AddModelError(nameof(form.Comment), "Enter a reason for this status change.");
        if (risk.Status == RiskStatus.Materialized && form.Status is not (RiskStatus.Materialized or RiskStatus.Closed))
            ModelState.AddModelError(nameof(form.Status), "Keep an occurred risk as Materialized or mark it Resolved.");
        var keepingLinkedIssue = form.Status == RiskStatus.Closed && form.LinkedIssueId == risk.LinkedIssueId;
        if (form.LinkedIssueId is int issueId && !keepingLinkedIssue &&
            (form.Status != RiskStatus.Materialized ||
             !await db.ProjectIssues.AnyAsync(issue => issue.Id == issueId && issue.ProjectId == risk.ProjectId)))
            ModelState.AddModelError(nameof(form.LinkedIssueId), "Choose an issue from this project when marking the risk Materialized.");

        User? owner = null;
        if (form.OwnerId is int ownerId)
        {
            owner = await RiskOwners(risk.Project).SingleOrDefaultAsync(user => user.Id == ownerId);
            if (owner is null) ModelState.AddModelError(nameof(form.OwnerId), "Choose an owner from this project's formation.");
        }
        if (!ModelState.IsValid)
        {
            await db.Entry(risk).Collection(item => item.History).LoadAsync();
            return await RiskReview(risk, form);
        }

        risk.OwnerId = owner?.Id;
        risk.Owner = owner?.DisplayName ?? "";
        risk.ActionPlan = form.ActionPlan?.Trim();
        risk.Disposition = form.Disposition;
        risk.Version = Guid.NewGuid();
        var comment = form.Comment?.Trim();
        if (risk.SignalKey == null && form.Status.HasValue)
        {
            risk.Status = form.Status.Value;
            if (form.Status != RiskStatus.Closed) risk.LinkedIssueId = form.LinkedIssueId;
        }
        var summary = $"{risk.StatusLabel}. {risk.DispositionLabel}. Owner: {(owner is null ? "Unassigned" : risk.Owner)}.";
        db.RiskUpdates.Add(new RiskUpdate
        {
            ProjectRiskId = risk.Id, PostedAt = DateTime.UtcNow, Author = User.Identity?.Name ?? "PMIS",
            Note = string.IsNullOrWhiteSpace(comment) ? summary : $"{summary} {comment}"
        });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("This risk changed. Reopen it from the register before saving."); }
        TempData["Notice"] = "Risk review saved.";
        return RedirectToAction(nameof(EditRisk), new { id });
    }

    private bool CanReviewRisk(ProjectRisk risk) =>
        risk.SignalKey == null && risk.Status != RiskStatus.Closed && risk.Project.ProjectStatus is not ("Completed" or Project.CancelledStatus) &&
        (User.IsInRole(Role.Administrator) || User.IsInRole(Role.CommandingOfficer) ||
         (User.IsInRole(Role.Manager) &&
          int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var accountId) &&
          risk.Project.ManagerID == accountId));

    private IQueryable<User> RiskOwners(Project project) =>
        db.Users.AsNoTracking().Where(user => user.Division == project.Division || user.Id == project.ManagerID);

    private async Task<IActionResult> RiskReview(ProjectRisk risk, RiskReviewForm form)
    {
        var canReview = CanReviewRisk(risk);
        ViewData["CanReview"] = canReview;
        ViewData["Risk"] = risk;
        if (canReview)
        {
            await LoadRiskOwners(risk.Project);
            if (risk.SignalKey == null)
                ViewData["RelatedIssues"] = new SelectList(await db.ProjectIssues.AsNoTracking()
                    .Where(issue => issue.ProjectId == risk.ProjectId).OrderBy(issue => issue.Title).ToListAsync(),
                    nameof(ProjectIssue.Id), nameof(ProjectIssue.Title));
        }
        return View("EditRisk", form);
    }

    private async Task LoadRiskOwners(Project project)
    {
        var owners = await RiskOwners(project).OrderBy(user => user.FullName ?? user.UserName).ToListAsync();
        ViewData["Owners"] = owners.Select(user => new SelectListItem(user.AssignmentLabel, user.Id.ToString())).ToArray();
    }
}
