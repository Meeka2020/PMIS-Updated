using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;

namespace PMIS.Controllers;

[Authorize(Roles = Role.DepartmentManagers)]
public class UpdatesController(PMISDbContext db, ProjectAccess access) : Controller
{
    public async Task<IActionResult> Create(int projectId)
    {
        if (!await LoadEditor(projectId))
            return NotFound();
        return View("Edit", new ProjectUpdate { ProjectId = projectId, UpdatedOn = JamaicaTime.FromUtc(DateTime.UtcNow).Date });
    }

    [HttpPost]
    public async Task<IActionResult> Create(int projectId,
        [Bind("UpdatedOn,Highlights,Risks,NextSteps,Issues")] ProjectUpdate update, bool registersReviewed)
    {
        if (!await LoadProjectName(projectId))
            return NotFound();
        update.ProjectId = projectId;
        ValidateRegisterReview(registersReviewed);
        if (!ModelState.IsValid)
        {
            await LoadRegisters(projectId);
            return View("Edit", update);
        }

        if (int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
            update.SubmittedById = accountId;
        db.Updates.Add(update);
        await db.SaveChangesAsync();
        TempData["Notice"] = "Weekly update added.";
        return BackToProject(projectId);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var update = await VisibleUpdates().AsNoTracking().SingleOrDefaultAsync(update => update.Id == id);
        if (update == null || !await LoadEditor(update.ProjectId))
            return NotFound();
        ViewData["SavedUpdate"] = update;
        return View(update);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, [Bind("UpdatedOn,Highlights,Risks,NextSteps,Issues,Version")] ProjectUpdate input,
        bool registersReviewed)
    {
        var update = await VisibleUpdates().SingleOrDefaultAsync(update => update.Id == id);
        if (update == null)
            return NotFound();
        input.Id = id;
        input.ProjectId = update.ProjectId;
        input.SubmittedById = update.SubmittedById;
        ValidateRegisterReview(registersReviewed);
        if (!ModelState.IsValid)
        {
            if (!await LoadEditor(update.ProjectId))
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

    [HttpPost]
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

    private IQueryable<ProjectUpdate> VisibleUpdates() => access.For(User).SelectMany(project => project.Updates);

    private void ValidateRegisterReview(bool registersReviewed)
    {
        ViewData["RegistersReviewed"] = registersReviewed;
        if (!registersReviewed)
            ModelState.AddModelError("registersReviewed", "Confirm you reviewed the project risks and issues.");
    }

    private async Task<bool> LoadEditor(int projectId)
    {
        if (!await LoadProjectName(projectId))
            return false;
        await LoadRegisters(projectId);
        return true;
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
        var name = await access.For(User).Where(project => project.ProjectID == id)
            .Select(project => project.ProjectName).SingleOrDefaultAsync();
        ViewData["ProjectName"] = name;
        return name != null;
    }
    private RedirectToActionResult BackToProject(int id) => RedirectToAction("Details", "Projects", new { id, view = "updates" });
}
