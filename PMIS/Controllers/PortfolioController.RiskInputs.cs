using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class PortfolioController
{
    [HttpGet, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> AssessmentInputs(int id)
    {
        var project = await RiskInputProjects().SingleOrDefaultAsync(project => project.ProjectID == id);
        if (project is null) return NotFound();
        var input = await db.RiskInputs.AsNoTracking().SingleOrDefaultAsync(input => input.ProjectId == id);
        return await AssessmentInputsPage(project, input ?? new ProjectRiskInputs { ProjectId = id, Version = Guid.Empty });
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> SaveAssessmentInputs(int id,
        [Bind("ActualCost,AllocatedHours,AvailableHours,Version")] ProjectRiskInputs form)
    {
        var project = await RiskInputProjects().SingleOrDefaultAsync(project => project.ProjectID == id);
        if (project is null) return NotFound();
        form.ProjectId = id;
        if (!ModelState.IsValid) return await AssessmentInputsPage(project, form);
        var saved = await db.RiskInputs.SingleOrDefaultAsync(input => input.ProjectId == id);
        if ((saved?.Version ?? Guid.Empty) != form.Version)
            return Conflict("These inputs changed. Reopen the assessment inputs and try again.");
        if (saved is null)
        {
            saved = new ProjectRiskInputs { ProjectId = id };
            db.RiskInputs.Add(saved);
        }
        saved.ActualCost = form.ActualCost;
        saved.AllocatedHours = form.AllocatedHours;
        saved.AvailableHours = form.AvailableHours;
        saved.Version = Guid.NewGuid();
        return await SaveAssessmentSource(id);
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> SaveDependency(int id, int? dependencyId,
        [Bind("Title,PlannedDelivery,Delivered,Version")] ProjectDependency form)
    {
        if (!await RiskInputProjects().AnyAsync(project => project.ProjectID == id)) return NotFound();
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Enter a deliverable name and a valid planned delivery date.";
            return RedirectToAction(nameof(AssessmentInputs), new { id });
        }
        ProjectDependency item;
        if (dependencyId is int existingId)
        {
            var existing = await db.ProjectDependencies.SingleOrDefaultAsync(item => item.Id == existingId && item.ProjectId == id);
            if (existing is null) return NotFound();
            if (existing.Version != form.Version)
                return Conflict("This dependency changed. Reopen the assessment inputs and try again.");
            item = existing;
        }
        else
        {
            item = new ProjectDependency { ProjectId = id };
            db.ProjectDependencies.Add(item);
        }
        item.Title = form.Title.Trim();
        item.PlannedDelivery = form.PlannedDelivery;
        item.Delivered = form.Delivered;
        item.Version = Guid.NewGuid();
        return await SaveAssessmentSource(id);
    }

    private IQueryable<Project> RiskInputProjects()
    {
        var projects = access.For(User);
        if (User.IsInRole(Role.Administrator) || User.IsInRole(Role.CommandingOfficer))
            return projects;
        return int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id)
            ? projects.Where(project => project.ManagerID == id) : projects.Where(project => false);
    }

    private async Task<IActionResult> AssessmentInputsPage(Project project, ProjectRiskInputs form)
    {
        ViewData["Project"] = project;
        ViewData["Dependencies"] = await db.ProjectDependencies.AsNoTracking()
            .Where(item => item.ProjectId == project.ProjectID).OrderBy(item => item.PlannedDelivery).ThenBy(item => item.Id)
            .ToListAsync();
        return View(nameof(AssessmentInputs), form);
    }

    private async Task<IActionResult> SaveAssessmentSource(int id)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException error) when (error is DbUpdateConcurrencyException ||
            error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            return Conflict("The project assessment inputs changed. Reopen them and try again.");
        }
        TempData["Notice"] = "Assessment inputs saved. The next risk assessment will use them.";
        return RedirectToAction(nameof(AssessmentInputs), new { id });
    }
}
