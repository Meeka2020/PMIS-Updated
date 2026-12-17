using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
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
        var query = VisibleRisks().AsNoTracking().Where(risk => legacy ? risk.SignalKey == null : risk.SignalKey != null);
        search = search?.Trim();
        var matrix = view == "matrix";
        var history = view == "history" || (allWeeklyRisks && !matrix);
        var cell = !legacy && !matrix && !history && likelihood is >= 1 and <= 5 && impact is >= 1 and <= 5;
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
        var coverage = await active.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(), Assessed = group.Count(project => project.LastRiskAssessmentAt != null),
            LastRun = group.Max(project => project.LastRiskAssessmentAt)
        }).SingleOrDefaultAsync();
        ViewData["LastAssessment"] = coverage?.LastRun;
        ViewData["AssessmentStatus"] = coverage switch
        {
            null => "No open projects",
            { Assessed: 0 } => "Awaiting first assessment",
            { Assessed: var assessed, Total: var total } when assessed < total => $"Assessed {assessed} of {total} open projects",
            _ => "All open projects assessed"
        };
        ViewData["LegacyRisks"] = legacy;
        var counts = await query.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(),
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
        var registerTotal = !history && !matrix ? await query.CountAsync() : 0;
        var registerPage = Math.Clamp(page, 1, Math.Max(1,
            (int)Math.Ceiling((double)registerTotal / RiskRegister.RegisterPageSize)));
        var ordered = query.Include(risk => risk.Project).OrderBy(risk => risk.Status >= RiskStatus.Materialized)
            .ThenByDescending(risk => risk.Likelihood * risk.ImpactScore).ThenBy(risk => risk.DueDate).ThenBy(risk => risk.Id);
        var rows = history ? [] : await (matrix ? ordered : ordered
            .Skip((registerPage - 1) * RiskRegister.RegisterPageSize).Take(RiskRegister.RegisterPageSize)).ToListAsync();
        var noteProjects = projects.Where(p => (!projectId.HasValue || p.ProjectID == projectId) &&
            (string.IsNullOrWhiteSpace(formation) || p.Division == formation));
        var weeklyNotes =
            from project in noteProjects
            from update in project.Updates
            where update.Risks != null && update.Risks.Trim() != ""
            orderby update.UpdatedOn descending, update.Id descending
            select new WeeklyRiskNote(project.ProjectID, project.ProjectName, update.UpdatedOn, update.Risks!);
        var historyTotal = history ? await weeklyNotes.CountAsync() : 0;
        var lastPage = Math.Max(1, (int)Math.Ceiling((double)historyTotal / RiskRegister.HistoryPageSize));
        page = Math.Clamp(page, 1, lastPage);
        var notes = await (history
            ? weeklyNotes.Skip((page - 1) * RiskRegister.HistoryPageSize).Take(RiskRegister.HistoryPageSize)
            : weeklyNotes.Take(RiskRegister.WeeklyPreviewSize + 1)).ToListAsync();
        return View(new RiskRegister(rows, notes, counts?.Total ?? 0, counts?.High ?? 0,
            counts?.Medium ?? 0, counts?.Low ?? 0, page, historyTotal, registerPage, registerTotal));
    }


    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> AssessRisks([FromServices] RiskAssessment assessment, int? projectId, string? formation,
        CancellationToken cancellationToken)
    {
        var scope = access.For(User);
        if (projectId is int id) scope = scope.Where(project => project.ProjectID == id);
        if (!string.IsNullOrWhiteSpace(formation)) scope = scope.Where(project => project.Division == formation);
        try
        {
            var total = await assessment.RunAsync(scope, cancellationToken);
            TempData["Notice"] = $"Assessment complete. {total:N0} risk condition(s) detected.";
        }
        catch (Exception error) when (error is DbUpdateConcurrencyException or SqlException { Number: 50000 })
        {
            TempData["Error"] = "The assessment could not finish because another update was in progress. Refresh the assessment to retry.";
        }
        return RedirectToAction(nameof(Risks), new { projectId, formation });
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
            Version = risk.Version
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
        var summary = $"{risk.DispositionLabel}. Owner: {(owner is null ? "Unassigned" : risk.Owner)}.";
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
        risk.SignalKey != null && risk.IsOpen &&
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
            var owners = await RiskOwners(risk.Project).OrderBy(user => user.FullName ?? user.UserName).ToListAsync();
            ViewData["Owners"] = owners.Select(user => new SelectListItem(user.AssignmentLabel, user.Id.ToString())).ToArray();
        }
        return View("EditRisk", form);
    }
}
