using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;
using PMIS.Services;

namespace PMIS.Controllers;

[Authorize(Roles = Role.ProjectRoles)]
public partial class PortfolioController(ProjectAccess access, PMISDbContext db, IWebHostEnvironment environment) : Controller
{
    public async Task<IActionResult> Milestones(int? projectId, string? status, bool dueSoon = false,
        string? search = null, int page = 1, int pageSize = 5, bool export = false, string? targetDate = null,
        string? exportFormat = null)
    {
        var visible = access.For(User).AsNoTracking();
        var projects = await visible.OrderBy(project => project.ProjectName).ToListAsync();
        ViewData["Projects"] = projects;
        if (User.IsInRole(Role.Manager) && !User.IsInRole(Role.Administrator) && !User.IsInRole(Role.CommandingOfficer) &&
            int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var accountId))
            ViewData["MilestoneFormation"] = await db.Users.Where(user => user.Id == accountId).Select(user => user.Division).SingleOrDefaultAsync();
        ViewData["ProjectId"] = projectId;
        ViewData["Status"] = status;
        dueSoon = dueSoon || targetDate == "soon";
        var upcoming = targetDate == "upcoming";
        ViewData["MilestoneTargetDate"] = dueSoon ? "soon" : upcoming ? "upcoming" : null;
        search = search?.Trim();
        ViewData["Search"] = search;
        var today = DateTime.Today;
        var scopedProjects = visible.Where(project => !projectId.HasValue || project.ProjectID == projectId);
        var milestones = await scopedProjects.MilestoneSchedule().ToListAsync();
        var ownerIds = milestones.Select(item => item.Milestone.OwnerId ?? item.ManagerId).Distinct().ToArray();
        var owners = await db.Users.Where(user => ownerIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.UserName);
        var rows = milestones.Select(item => item.ToPortfolioMilestone(DateOnly.FromDateTime(today),
                owners.GetValueOrDefault(item.Milestone.OwnerId ?? item.ManagerId) ?? "Unassigned"))
            .Where(milestone => !dueSoon || milestone.IsDueSoon(today))
            .Where(milestone => !upcoming || milestone.IsUpcoming(today))
            .Where(milestone => string.IsNullOrWhiteSpace(status) || milestone.Status == status)
            .Where(milestone => string.IsNullOrEmpty(search) ||
                milestone.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                milestone.ProjectName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                milestone.Owner.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(milestone => milestone.TargetDate).ThenBy(milestone => milestone.MilestoneId).ToList();
        if (export && string.Equals(exportFormat, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            using var logo = environment.WebRootFileProvider.GetFileInfo("images/jcf-logo.png").CreateReadStream();
            return File(MilestoneExport.CreateWorkbook(rows, logo),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "pmis-milestones.xlsx");
        }

        if (export)
            return File(MilestoneExport.CreateCsv(rows), "text/csv; charset=utf-8", "pmis-milestones.csv");

        pageSize = pageSize is 5 or 10 or 25 or 50 ? pageSize : 5;
        var pageCount = Math.Max(1, (int)Math.Ceiling((double)rows.Count / pageSize));
        page = Math.Clamp(page, 1, pageCount);
        ViewData["MilestoneTotals"] = rows.GroupBy(row => row.Status).ToDictionary(group => group.Key, group => group.Count());
        ViewData["TotalRows"] = rows.Count;
        ViewData["Page"] = page;
        ViewData["PageSize"] = pageSize;
        return View(rows.Skip((page - 1) * pageSize).Take(pageSize).ToList());
    }

    public async Task<IActionResult> Schedule(int? projectId, string? status, string? search)
    {
        status = ProjectTask.NormalizeStatus(status);
        var visible = access.For(User).AsNoTracking();
        ViewData["Projects"] = await visible.OrderBy(project => project.ProjectName).ToListAsync();
        ViewData["ProjectId"] = projectId;
        ViewData["Status"] = status;
        ViewData["Search"] = search;
        var rows = from project in visible
                   from task in project.Tasks
                   join account in db.Users on task.AssigneeId equals (int?)account.Id into primaryAssignees
                   from account in primaryAssignees.DefaultIfEmpty()
                   select new { Project = project, Task = task, UserName = account == null ? null : account.UserName };
        if (projectId.HasValue)
            rows = rows.Where(row => row.Project.ProjectID == projectId.Value);
        if (!string.IsNullOrWhiteSpace(status))
            rows = rows.Where(row => row.Task.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
            rows = rows.Where(row => row.Task.Subject.Contains(search));
        var schedule = await rows.OrderBy(row => row.Task.EndDate).ThenBy(row => row.Task.Id)
            .Select(row => new
            {
                row.Task.Id, row.Project.ProjectID, row.Project.ProjectName,
                row.Task.Subject, row.Task.Status, row.Task.EndDate, row.UserName,
                AdditionalNames = db.Users.Where(user => row.Task.AdditionalAssignees.Any(item => item.UserId == user.Id))
                    .OrderBy(user => user.UserName).Select(user => user.UserName).ToList()
            }).ToListAsync();
        return View(schedule.Select(row => new PortfolioTask(row.Id, row.ProjectID, row.ProjectName, row.Subject,
            row.Status, row.EndDate, string.Join(", ", row.AdditionalNames.Prepend(row.UserName)
                .Where(name => !string.IsNullOrWhiteSpace(name))))).ToList());
    }

    [Authorize(Roles = Role.InventoryManagers)]
    public IActionResult Resources(int? projectId, string? search) =>
        RedirectToAction(nameof(ResourcesController.Index), "Resources", new { projectId, search });

}
