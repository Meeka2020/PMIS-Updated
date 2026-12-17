using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Globalization;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class PortfolioController
{
    private int? IssueReporterId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private IQueryable<IssueUpdate> OriginalIssueReports() =>
        db.IssueUpdates.AsNoTracking().Where(update =>
            update.Note.StartsWith("Issue reported") || update.Note.StartsWith("Demo issue reported"));

    private async Task<Dictionary<int, string>> IssueReporterNames(int[] accountIds)
    {
        var accounts = await db.Users.AsNoTracking().Where(user => accountIds.Contains(user.Id)).ToListAsync();
        return accounts.ToDictionary(user => user.Id, user => user.DisplayName);
    }

    private IQueryable<ProjectIssue> VisibleIssues()
    {
        var reporterId = IssueReporterId;
        var projects = access.For(User);
        return db.ProjectIssues.Where(issue => projects.Any(project => project.ProjectID == issue.ProjectId) ||
            reporterId.HasValue && issue.ReportedById == reporterId);
    }

    public async Task<IActionResult> Issues(int? projectId, string? formation, IssueSeverity? severity,
        IssueStatus? status, string? owner, bool mine = false, bool history = false,
        DateOnly? fromDate = null, DateOnly? toDate = null, string? dateField = null, int page = 1, string? summary = null)
    {
        var projects = access.For(User);
        ViewData["CanReportIssue"] = await access.ReportingProjects(User)
            .AnyAsync(project => !projectId.HasValue || project.ProjectID == projectId);
        var query = VisibleIssues().AsNoTracking();
        if (history)
            mine = false;
        if (mine)
        {
            var reporterId = IssueReporterId;
            query = query.Where(issue => reporterId.HasValue && issue.ReportedById == reporterId);
        }
        ViewData["MyIssues"] = mine;
        ViewData["IssuesHistory"] = history;
        var byDueDate = !history && dateField == "due";
        if (fromDate > toDate)
            ModelState.AddModelError("", "The end date must be on or after the start date.");
        ViewData["FromDate"] = fromDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ViewData["ToDate"] = toDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ViewData["IssueDateField"] = byDueDate ? "due" : "reported";
        ViewData["IssueFilters"] = new Dictionary<string, string?>
        {
            ["projectId"] = projectId?.ToString(CultureInfo.InvariantCulture),
            ["formation"] = formation,
            ["fromDate"] = ViewData["FromDate"] as string,
            ["toDate"] = ViewData["ToDate"] as string
        };
        var start = fromDate?.ToDateTime(TimeOnly.MinValue);
        var end = toDate?.ToDateTime(TimeOnly.MaxValue);
        if (projectId.HasValue) query = query.Where(i => i.ProjectId == projectId);
        if (!string.IsNullOrWhiteSpace(formation)) query = query.Where(i => i.Project.Division == formation);
        if (!history && start.HasValue) query = query.Where(i => (byDueDate ? i.DueDate : i.ReportedAt) >= start);
        if (!history && end.HasValue) query = query.Where(i => (byDueDate ? i.DueDate : i.ReportedAt) <= end);
        var today = JamaicaTime.FromUtc(DateTime.UtcNow).Date;
        ViewData["IssueToday"] = today;
        var counts = await query.GroupBy(_ => 1).Select(group => new
        {
            Open = group.Count(issue => issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress),
            Critical = group.Count(issue => issue.Severity == IssueSeverity.Critical &&
                (issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress)),
            Overdue = group.Count(issue => issue.DueDate < today &&
                (issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress)),
            Resolved = group.Count(issue => issue.Status == IssueStatus.Resolved || issue.Status == IssueStatus.Closed)
        }).SingleOrDefaultAsync();
        ViewData["Projects"] = new SelectList(await projects.OrderBy(p => p.ProjectName).ToListAsync(),
            nameof(Project.ProjectID), nameof(Project.ProjectName), projectId);
        ViewData["Formations"] = new SelectList(await projects.Select(p => p.Division).Distinct().OrderBy(x => x).ToListAsync(), formation);
        ViewData["Severity"] = severity?.ToString();
        ViewData["Status"] = status?.ToString();
        var openIssues = query.Where(i => i.Status == IssueStatus.Open || i.Status == IssueStatus.InProgress);
        query = summary switch
        {
            "open" => openIssues,
            "critical" => openIssues.Where(i => i.Severity == IssueSeverity.Critical),
            "overdue" => openIssues.Where(i => i.DueDate < today),
            "resolved" => query.Where(i => i.Status == IssueStatus.Resolved || i.Status == IssueStatus.Closed),
            _ => query
        };
        ViewData["IssueSummary"] = summary;
        if (severity.HasValue) query = query.Where(i => i.Severity == severity);
        if (status.HasValue) query = query.Where(i => i.Status == status);
        if (!string.IsNullOrWhiteSpace(owner)) query = query.Where(i => i.Owner == owner);
        var showRegister = !history && ModelState.IsValid;
        var pagination = new ListPagination(page, showRegister ? await query.CountAsync() : 0, 8, nameof(Issues),
            "issues", new((Dictionary<string, string?>)ViewData["IssueFilters"]!)
            {
                ["mine"] = mine ? "true" : null, ["severity"] = severity?.ToString(), ["status"] = status?.ToString(),
                ["owner"] = owner, ["dateField"] = dateField, ["summary"] = summary
            }, Fragment: "issue-results");
        ViewData["IssuePagination"] = pagination;
        var rows = !showRegister ? [] : await query.Include(i => i.Project).OrderBy(i => i.Status >= IssueStatus.Resolved)
            .ThenByDescending(i => i.Severity).ThenBy(i => i.DueDate).ThenBy(i => i.Id)
            .Skip(pagination.Offset).Take(pagination.PageSize).ToListAsync();
        var noteProjects = projects.Where(p => (!projectId.HasValue || p.ProjectID == projectId) &&
            (string.IsNullOrWhiteSpace(formation) || p.Division == formation));
        var weeklyNotes =
            from project in noteProjects
            from update in project.Updates
            where update.Issues != null && update.Issues.Trim() != "" &&
                (byDueDate || (!start.HasValue || update.UpdatedOn >= start) && (!end.HasValue || update.UpdatedOn <= end))
            orderby update.UpdatedOn descending, update.Id descending
            select new WeeklyIssueNote(update.Id, project.ProjectID, project.ProjectName, update.UpdatedOn, update.Issues!, update.SubmittedById);
        var historyTotal = history && ModelState.IsValid ? await weeklyNotes.CountAsync() : 0;
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)historyTotal / IssueRegister.HistoryPageSize)));
        var notes = mine || !ModelState.IsValid ? [] : await (history
            ? weeklyNotes.Skip((page - 1) * IssueRegister.HistoryPageSize).Take(IssueRegister.HistoryPageSize)
            : weeklyNotes.Take(IssueRegister.PreviewSize + 1)).ToListAsync();
        if (Role.DepartmentManagers.Split(',').Any(User.IsInRole))
        {
            var reporterIds = rows.Select(issue => issue.ReportedById)
                .Concat(notes.Select(note => note.SubmittedById)).OfType<int>().Distinct().ToArray();
            var reporterNames = await IssueReporterNames(reporterIds);
            ViewData["IssueReporters"] = reporterNames;
            var missingIds = rows.Where(issue => issue.ReportedById is not int id || !reporterNames.ContainsKey(id))
                .Select(issue => issue.Id).ToArray();
            var originalReports = OriginalIssueReports();
            ViewData["OriginalIssueReporters"] = await db.ProjectIssues.AsNoTracking()
                .Where(issue => missingIds.Contains(issue.Id))
                .Select(issue => new
                {
                    issue.Id,
                    Author = originalReports.Where(update => update.ProjectIssueId == issue.Id)
                        .OrderBy(update => update.PostedAt).ThenBy(update => update.Id)
                        .Select(update => update.Author).FirstOrDefault()
                }).ToDictionaryAsync(issue => issue.Id, issue => issue.Author);
        }
        return View(new IssueRegister(rows, notes, counts?.Open ?? 0, counts?.Critical ?? 0,
            counts?.Overdue ?? 0, counts?.Resolved ?? 0, page, historyTotal));
    }

    [HttpGet]
    public async Task<IActionResult> EditIssue(int? id, int? projectId, int? taskId, int? milestoneId)
    {
        if (id is null)
        {
            if (projectId is null) return await ChooseReportingProject(nameof(EditIssue));
            if (IssueReporterId is not int accountId) return Forbid();
            if (!await access.ReportingProjects(User).AnyAsync(project => project.ProjectID == projectId)) return NotFound();
            await ValidateIssueWork(projectId.Value, accountId, taskId, milestoneId);
            if (!ModelState.IsValid) return NotFound();
            return await IssueEditor(new IssueForm { ProjectId = projectId.Value, TaskId = taskId, MilestoneId = milestoneId }, null);
        }
        var issue = await VisibleIssues().Include(i => i.Project).Include(i => i.History).SingleOrDefaultAsync(i => i.Id == id);
        if (issue is null) return NotFound();
        return await IssueEditor(new IssueForm
        {
            ProjectId = issue.ProjectId, Title = issue.Title, Description = issue.Description,
            DueDate = issue.DueDate, Impact = issue.Impact, ActionPlan = issue.ActionPlan, Status = issue.Status,
            Severity = issue.Severity, RiskUpdateId = issue.RiskUpdateId, Version = issue.Version
        }, issue);
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteIssue(int id, Guid version, int? projectId, bool mine)
    {
        if (IssueReporterId is not int accountId) return Forbid();
        var issue = await VisibleIssues().Include(item => item.Project).SingleOrDefaultAsync(item => item.Id == id);
        if (issue is null) return NotFound();
        if (!User.IsInRole(Role.Administrator) && !User.IsInRole(Role.CommandingOfficer) &&
            (!User.IsInRole(Role.Manager) || issue.Project.ManagerID != accountId))
            return Forbid();
        if (issue.Version != version) return Conflict("This issue changed. Reload the register before deleting it.");

        issue.DeletedAt = DateTime.UtcNow;
        issue.DeletedById = accountId;
        issue.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("This issue changed. Reload the register before deleting it.");
        }
        TempData["Notice"] = "Issue deleted.";
        return RedirectToAction(nameof(Issues), new { projectId, mine = mine ? (bool?)true : null });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditIssue(int? id, IssueForm form)
    {
        var issue = id.HasValue
            ? await VisibleIssues().Include(i => i.Project).Include(i => i.History).SingleOrDefaultAsync(i => i.Id == id)
            : null;
        if (id.HasValue && issue is null) return NotFound();
        if (IssueReporterId is not int accountId) return Forbid();
        if (issue is not null && !await CanEditIssue(issue)) return Forbid();
        var projectId = issue?.ProjectId ?? form.ProjectId;
        if (issue is not null && form.ProjectId != projectId)
            ModelState.AddModelError(nameof(form.ProjectId), "An existing issue stays with its project.");
        var project = issue?.Project;
        if (issue is null)
        {
            project = await access.ReportingProjects(User).AsNoTracking().SingleOrDefaultAsync(p => p.ProjectID == projectId);
            if (project is null) return NotFound();
            await ValidateIssueWork(projectId, accountId, form.TaskId, form.MilestoneId);
        }
        if (form.RiskUpdateId.HasValue && !await db.Updates.AnyAsync(u =>
            u.Id == form.RiskUpdateId && u.ProjectId == projectId && u.Risks != null && u.Risks.Trim() != ""))
            ModelState.AddModelError(nameof(form.RiskUpdateId), "Choose a risk update from this project.");
        if (issue is not null && issue.Version != form.Version)
            return Conflict("This issue changed. Reopen it from the register before saving.");
        if (!ModelState.IsValid) return await IssueEditor(form, issue);

        var now = DateTime.UtcNow;
        var previous = issue is null ? "Issue reported." :
            $"Updated from {issue.StatusLabel}, {issue.Severity}, owned by {issue.Owner}.";
        if (issue is null)
        {
            var manager = await db.Users.Where(user => user.Id == project!.ManagerID)
                .Select(user => user.UserName).SingleOrDefaultAsync();
            issue = new ProjectIssue
            {
                ProjectId = projectId, ReportedAt = now, ReportedById = accountId,
                SourceTaskId = form.TaskId, SourceMilestoneId = form.MilestoneId,
                Owner = string.IsNullOrWhiteSpace(manager) ? "Project Manager" : manager[..Math.Min(manager.Length, 100)]
            };
        }
        issue.Title = form.Title.Trim();
        issue.Description = form.Description.Trim();
        issue.DueDate = form.DueDate!.Value.Date;
        issue.Impact = form.Impact?.Trim();
        issue.ActionPlan = form.ActionPlan?.Trim();
        issue.Status = id.HasValue ? form.Status : IssueStatus.Open;
        issue.Severity = form.Severity;
        issue.RiskUpdateId = form.RiskUpdateId;
        issue.Version = Guid.NewGuid();
        var summary = $"{previous} Status: {issue.StatusLabel}. Severity: {issue.Severity}. Owner: {issue.Owner}.";
        issue.History.Add(new IssueUpdate
        {
            PostedAt = now, Author = User.Identity?.Name ?? "PMIS",
            Note = string.IsNullOrWhiteSpace(form.Note) ? summary : $"{summary} {form.Note.Trim()}"
        });
        if (id is null) db.ProjectIssues.Add(issue);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("This issue changed. Reopen it from the register before saving.");
        }
        TempData["Notice"] = id.HasValue ? "Issue saved." : "Issue reported.";
        return RedirectToAction(nameof(Issues), new { projectId });
    }

    private async Task<bool> CanEditIssue(ProjectIssue issue)
    {
        if (IssueReporterId is not int accountId) return false;
        if (User.IsInRole(Role.Administrator) || User.IsInRole(Role.CommandingOfficer) ||
            (User.IsInRole(Role.Manager) && issue.Project.ManagerID == accountId)) return true;
        return issue.ReportedById == accountId &&
            await access.ReportingProjects(User).AnyAsync(project => project.ProjectID == issue.ProjectId);
    }

    private async Task ValidateIssueWork(int projectId, int accountId, int? taskId, int? milestoneId)
    {
        await ValidateReportingWork(projectId, accountId, taskId, milestoneId);
        if (taskId.HasValue && Role.IsTaskContributor(User) &&
            await db.WorkspaceSettings.AnyAsync(settings => settings.Id == WorkspaceSettings.WorkspaceId && !settings.TeamCanLogTaskIssues))
            ModelState.AddModelError(nameof(IssueForm.TaskId), "Task issue reporting is disabled for project team members.");
    }

    private async Task<IActionResult> IssueEditor(IssueForm form, ProjectIssue? issue)
    {
        var projects = access.For(User).AsNoTracking();
        ViewData["IssueProjectName"] = issue?.Project.ProjectName ??
            await projects.Where(project => project.ProjectID == form.ProjectId).Select(project => project.ProjectName).SingleAsync();
        ViewData["CanEditIssue"] = issue is null || await CanEditIssue(issue);
        if (issue is null && IssueReporterId is int accountId) await LoadReportingWork(form.ProjectId, accountId);
        var issueProjectId = form.ProjectId;
        var riskUpdates = await (from update in db.Updates
            join project in projects on update.ProjectId equals project.ProjectID
            where update.Risks != null && update.Risks.Trim() != "" &&
                update.ProjectId == issueProjectId
            orderby update.UpdatedOn descending
            select new { update.Id, project.ProjectName, update.UpdatedOn }).ToListAsync();
        ViewData["RiskUpdates"] = riskUpdates.Select(u => new SelectListItem(
            $"{u.ProjectName} · {u.UpdatedOn:dd MMM yyyy}", u.Id.ToString())).ToList();
        ViewData["Issue"] = issue;
        if (issue is not null)
        {
            string? reporter = null;
            if (issue.ReportedById is int reporterId)
                reporter = (await IssueReporterNames([reporterId])).GetValueOrDefault(reporterId);
            ViewData["IssueReporter"] = reporter ?? await OriginalIssueReports()
                .Where(update => update.ProjectIssueId == issue.Id).OrderBy(update => update.PostedAt).ThenBy(update => update.Id)
                .Select(update => update.Author).FirstOrDefaultAsync() ?? "Reporter not recorded";
        }
        return View("EditIssue", form);
    }
}
