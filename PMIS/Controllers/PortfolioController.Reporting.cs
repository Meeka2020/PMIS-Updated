using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class PortfolioController
{
    private async Task<IActionResult> ChooseReportingProject(string action)
    {
        var projects = await access.ReportingProjects(User).OrderBy(project => project.ProjectName)
            .Select(project => new SelectListItem(project.ProjectName, project.ProjectID.ToString())).ToListAsync();
        ViewData["ReportAction"] = action;
        ViewData["Title"] = action == nameof(CreateRisk) ? "Record Risk" : "Report Issue";
        return View("ChooseReportingProject", projects);
    }

    private async Task LoadReportingWork(int projectId, int accountId)
    {
        var tasks = await access.ReportingTasks(projectId, accountId).OrderBy(task => task.Subject).ThenBy(task => task.Id)
            .Select(task => new ReportingTaskDetails(task.Id, task.Subject, task.Status, task.StartDate, task.EndDate)).ToListAsync();
        ViewData["ReportingTaskDetails"] = tasks;
        ViewData["ReportingTasks"] = tasks.Select(task => new SelectListItem(task.Subject, task.Id.ToString())).ToArray();
        ViewData["ReportingMilestones"] = await access.ReportingMilestones(projectId, accountId).OrderBy(milestone => milestone.Title)
            .Select(milestone => new SelectListItem(milestone.Title, milestone.Id.ToString())).ToListAsync();
    }

    private async Task ValidateReportingWork(int projectId, int accountId, int? taskId, int? milestoneId)
    {
        if (taskId.HasValue && !await access.ReportingTasks(projectId, accountId).AnyAsync(task => task.Id == taskId))
            ModelState.AddModelError("TaskId", "Choose a task you are responsible for on this project.");
        if (milestoneId.HasValue && !await access.ReportingMilestones(projectId, accountId).AnyAsync(milestone => milestone.Id == milestoneId))
            ModelState.AddModelError("MilestoneId", "Choose a milestone you are responsible for on this project.");
        if (taskId.HasValue && milestoneId.HasValue &&
            !await db.Tasks.AnyAsync(task => task.Id == taskId && task.ProjectId == projectId && task.MilestoneId == milestoneId))
            ModelState.AddModelError("MilestoneId", "Choose the milestone linked to this task or leave one of the fields blank.");
    }
}
