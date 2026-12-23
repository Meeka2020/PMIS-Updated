using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;

namespace PMIS.Controllers;

[Authorize]
public class UpdatesController(PMISDbContext db, ProjectAccess access) : Controller
{
    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Create(int projectId)
    {
        if (!await LoadEditor(projectId))
            return NotFound();
        return View("Edit", new ProjectUpdate { ProjectId = projectId, UpdatedOn = JamaicaTime.FromUtc(DateTime.UtcNow).Date });
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Create(int projectId,
        [Bind("UpdatedOn,Highlights,Risks,NextSteps,Issues,TaskId,MilestoneId")] ProjectUpdate update, bool registersReviewed)
    {
        if (!await LoadProjectName(projectId))
            return NotFound();
        update.ProjectId = projectId;
        ValidateRegisterReview(registersReviewed);
        await ValidateLinks(update);
        if (!ModelState.IsValid)
        {
            await LoadRegisters(projectId);
            await LoadLinkOptions(projectId, null);
            return View("Edit", update);
        }

        if (int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
            update.SubmittedById = accountId;
        db.Updates.Add(update);
        await db.SaveChangesAsync();
        TempData["Notice"] = "Weekly update added.";
        return BackToProject(projectId);
    }

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Edit(int id)
    {
        var update = await VisibleUpdates().AsNoTracking().SingleOrDefaultAsync(update => update.Id == id);
        if (update == null || !await LoadEditor(update.ProjectId, update.TaskId))
            return NotFound();
        ViewData["SavedUpdate"] = update;
        return View(update);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Edit(int id, [Bind("UpdatedOn,Highlights,Risks,NextSteps,Issues,TaskId,MilestoneId,Version")] ProjectUpdate input,
        bool registersReviewed)
    {
        var update = await VisibleUpdates().SingleOrDefaultAsync(update => update.Id == id);
        if (update == null)
            return NotFound();
        input.Id = id;
        input.ProjectId = update.ProjectId;
        input.SubmittedById = update.SubmittedById;
        ValidateRegisterReview(registersReviewed);
        await ValidateLinks(input, update.TaskId);
        if (!ModelState.IsValid)
        {
            if (!await LoadEditor(update.ProjectId, update.TaskId))
                return NotFound();
            ViewData["SavedUpdate"] = update;
            return View(input);
        }

        db.Entry(update).Property(record => record.Version).OriginalValue = input.Version;
        input.Version = Guid.NewGuid();
        db.Entry(update).CurrentValues.SetValues(input);
        await db.SaveChangesAsync();
        TempData["Notice"] = "Weekly update saved.";
        return BackToProject(update.ProjectId);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Delete(int id)
    {
        var update = await VisibleUpdates().SingleOrDefaultAsync(update => update.Id == id);
        if (update == null)
            return NotFound();
        db.Updates.Remove(update);
        await db.SaveChangesAsync();
        TempData["Notice"] = "Weekly update deleted.";
        return BackToProject(update.ProjectId);
    }

    private IQueryable<ProjectUpdate> VisibleUpdates() => access.EditableProjects(User).SelectMany(project => project.Updates);

    private void ValidateRegisterReview(bool registersReviewed)
    {
        ViewData["RegistersReviewed"] = registersReviewed;
        if (!registersReviewed)
            ModelState.AddModelError("registersReviewed", "Confirm you reviewed the project risks and issues.");
    }

    private async Task<bool> LoadEditor(int projectId, int? savedTaskId = null)
    {
        if (!await LoadProjectName(projectId))
            return false;
        await LoadRegisters(projectId);
        await LoadLinkOptions(projectId, savedTaskId);
        return true;
    }

    private async Task ValidateLinks(ProjectUpdate update, int? savedTaskId = null)
    {
        if (update.TaskId is int taskId && !await ProjectTasks(update.ProjectId, savedTaskId).AnyAsync(task => task.Id == taskId))
            ModelState.AddModelError(nameof(ProjectUpdate.TaskId), "Select a task from this project.");
        if (update.MilestoneId is int milestoneId &&
            !await db.Milestones.AnyAsync(milestone => milestone.ProjectId == update.ProjectId && milestone.Id == milestoneId))
            ModelState.AddModelError(nameof(ProjectUpdate.MilestoneId), "Select a milestone from this project.");
    }

    private IQueryable<ProjectTask> ProjectTasks(int projectId, int? savedTaskId) =>
        db.Tasks.IgnoreQueryFilters().Where(task => task.ProjectId == projectId &&
            (task.DeletedAt == null || task.Id == savedTaskId));

    private async Task LoadLinkOptions(int projectId, int? savedTaskId)
    {
        var tasks = await ProjectTasks(projectId, savedTaskId).OrderBy(task => task.Subject).ThenBy(task => task.Id)
            .Select(task => new { task.Id, task.Subject, task.DeletedAt }).ToListAsync();
        ViewData["LinkedTasks"] = tasks.Select(task => new SelectListItem(
            $"TASK-{task.Id:D3} · {task.Subject}{(task.DeletedAt.HasValue ? " (deleted)" : "")}", task.Id.ToString())).ToArray();
        var milestones = await db.Milestones.Where(milestone => milestone.ProjectId == projectId)
            .OrderBy(milestone => milestone.TargetDate).ThenBy(milestone => milestone.Title).ThenBy(milestone => milestone.Id)
            .Select(milestone => new { milestone.Id, milestone.Title }).ToListAsync();
        ViewData["LinkedMilestones"] = new SelectList(milestones, "Id", "Title");
    }

    private async Task LoadRegisters(int projectId)
    {
        ViewData["ActiveRisks"] = await db.ProjectRisks.AsNoTracking().Where(risk => risk.ProjectId == projectId && risk.SignalKey == null &&
            (risk.Status == RiskStatus.Open || risk.Status == RiskStatus.Monitoring))
            .OrderByDescending(risk => risk.Likelihood * risk.ImpactScore).ThenBy(risk => risk.DueDate).ThenBy(risk => risk.Id)
            .ToListAsync();
        ViewData["ActiveIssues"] = await db.ProjectIssues.AsNoTracking().Where(issue => issue.ProjectId == projectId &&
            (issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress))
            .OrderByDescending(issue => issue.Severity).ThenBy(issue => issue.DueDate).ThenBy(issue => issue.Id)
            .ToListAsync();
    }

    private async Task<bool> LoadProjectName(int id)
    {
        var name = await access.EditableProjects(User).Where(project => project.ProjectID == id)
            .Select(project => project.ProjectName).SingleOrDefaultAsync();
        ViewData["ProjectName"] = name;
        return name != null;
    }
    private RedirectToActionResult BackToProject(int id) => RedirectToAction("Details", "Projects", new { id, view = "updates" });
}
