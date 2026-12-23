using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;

namespace PMIS.Controllers;

[Authorize]
public partial class TasksController(PMISDbContext db, ProjectAccess access, UserManager<User> users) : Controller
{
    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Index(string? search, int? projectId, string? status, int? assigneeId,
        DateOnly? due, int page = 1)
    {
        const int pageSize = 10;
        status = ProjectTask.NormalizeStatus(status);
        var projects = access.Browse(User).AsNoTracking();
        var tasks = VisibleTasks().AsNoTracking();
        var accounts = await db.Users.AsNoTracking().Where(user => tasks.Any(task => task.AssigneeId == user.Id ||
                task.AdditionalAssignees.Any(item => item.UserId == user.Id)))
            .OrderBy(user => user.FullName ?? user.UserName).ThenBy(user => user.Id).ToListAsync();
        var canIdentifyAssignees = Role.DepartmentManagers.Split(',').Any(User.IsInRole);
        var assignees = accounts.ToDictionary(user => user.Id,
            user => (string?)(canIdentifyAssignees ? user.AssignmentLabel : user.DisplayName));
        var projectList = await projects.OrderBy(project => project.ProjectName).ToListAsync();
        search = search?.Trim();
        if (!string.IsNullOrEmpty(search))
            tasks = tasks.Where(task => task.Subject.Contains(search));
        if (projectId.HasValue)
            tasks = tasks.Where(task => task.ProjectId == projectId.Value);
        if (!string.IsNullOrWhiteSpace(status))
            tasks = tasks.Where(task => task.Status == status);
        if (assigneeId.HasValue)
            tasks = tasks.Where(task => task.AssigneeId == assigneeId.Value ||
                task.AdditionalAssignees.Any(item => item.UserId == assigneeId.Value));
        if (due.HasValue)
        {
            var date = due.Value.ToDateTime(TimeOnly.MinValue);
            tasks = tasks.Where(task => task.EndDate.Date == date);
        }

        var total = await tasks.CountAsync();
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var rows = await tasks.Include(task => task.Project).Include(task => task.AdditionalAssignees)
            .OrderBy(task => task.EndDate).ThenBy(task => task.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return View(new TaskDirectory(rows, projectList, assignees, search, projectId, status, assigneeId, due, page, pageSize, total));
    }

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> New(int? projectId, bool fromMilestones = false)
    {
        var projects = access.EditableProjects(User).AsNoTracking().Where(project =>
            project.ProjectStatus != "Completed" && project.ProjectStatus != Project.CancelledStatus && project.ProjectStatus != Project.DeferredStatus);
        if (projectId.HasValue)
            return await projects.AnyAsync(project => project.ProjectID == projectId)
                ? RedirectToAction(nameof(Create), new { projectId, fromMilestones }) : NotFound();
        ViewData["FromMilestones"] = fromMilestones;
        return View(await projects.OrderBy(project => project.ProjectName).ToListAsync());
    }

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Create(int projectId, bool fromMilestones = false, int? boardPhase = null, int? milestoneId = null)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var project = await access.EditableProjects(User).Include(project => project.Milestones)
            .SingleOrDefaultAsync(project => project.ProjectID == projectId);
        if (project == null)
            return NotFound();
        if (fromMilestones)
            return RedirectToAction("EditMilestone", "Projects", new { id = projectId });
        if (project.ProjectStatus is "Completed" or Project.CancelledStatus or Project.DeferredStatus)
            return Conflict("Reopen the project before adding tasks.");

        if (!ModelState.IsValid || boardPhase.HasValue && !project.HasBoardPhase(boardPhase.Value))
            return BadRequest("Choose a phase bucket in this project.");
        var milestones = project.Milestones.Where(milestone => milestone.MatchesTaskPhase(boardPhase)).ToArray();
        if (milestones.Length == 0) return GoToMilestones(projectId, boardPhase);
        if (milestoneId.HasValue && !milestones.Any(milestone => milestone.Id == milestoneId))
            return NotFound();
        var task = new ProjectTask
        {
            ProjectId = projectId, StartDate = project.StartDate, EndDate = project.EndDate,
            BoardPhase = boardPhase, MilestoneId = milestoneId ?? (milestones.Length == 1 ? milestones[0].Id : null)
        };
        return await ShowForm(project, task);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Create(int projectId,
        [Bind("Subject,AssigneeId,StartDate,EndDate,Notes,BoardPhase,MilestoneId")] ProjectTask task, bool fromMilestones = false)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var project = await access.EditableProjects(User).Include(project => project.Milestones)
            .SingleOrDefaultAsync(project => project.ProjectID == projectId);
        if (project == null)
            return NotFound();
        if (fromMilestones)
            return RedirectToAction("EditMilestone", "Projects", new { id = projectId });
        if (project.ProjectStatus is "Completed" or Project.CancelledStatus or Project.DeferredStatus)
            return Conflict("Reopen the project before adding tasks.");

        if (project.Milestones.Count == 0) return GoToMilestones(projectId, null);
        task.ProjectId = projectId;
        if (task.StartDate != default && task.StartDate.Date < project.StartDate.Date)
            ModelState.AddModelError(nameof(task.StartDate), $"Start date must be on or after {project.StartDate:dd/MM/yyyy}.");
        if (task.EndDate != default && task.EndDate.Date > project.EndDate.Date)
            ModelState.AddModelError(nameof(task.EndDate), $"End date must be on or before {project.EndDate:dd/MM/yyyy}.");
        if (task.BoardPhase is { } phase && !project.HasBoardPhase(phase))
            ModelState.AddModelError(nameof(task.BoardPhase), "Choose a phase bucket in this project.");
        if (task.MilestoneId is not int milestoneId || !project.Milestones.Any(milestone =>
                milestone.Id == milestoneId && milestone.MatchesTaskPhase(task.BoardPhase)))
            ModelState.AddModelError(nameof(task.MilestoneId), "Choose a milestone from this project for the task.");
        await ValidateAssignee(project, task);
        if (!ModelState.IsValid)
            return await ShowForm(project, task);

        project.Version = Guid.NewGuid();
        db.Tasks.Add(task);
        await db.SaveChangesAsync();
        TempData["Notice"] = "Task added.";
        return RedirectToAction("Details", "Projects", new { id = projectId, view = "board", boardMilestone = task.MilestoneId });
    }

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Edit(int id, bool fromList = false)
    {
        ViewData["FromTaskList"] = fromList;
        var task = await VisibleTasks().Include(task => task.Project).Include(task => task.AdditionalAssignees)
            .SingleOrDefaultAsync(task => task.Id == id);
        if (task is null) return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        if (!await CanManageTaskDetails(task) && !IsAssignedToCurrentUser(task)) return Forbid();
        return await ShowForm(task.Project!, task);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Edit(int id,
        [Bind("Subject,AssigneeId,Status,StartDate,EndDate,Notes,Version")] ProjectTask input, bool fromList = false)
    {
        ViewData["FromTaskList"] = fromList;
        var task = await VisibleTasks().Include(task => task.Project).Include(task => task.AdditionalAssignees)
            .SingleOrDefaultAsync(task => task.Id == id);
        if (task == null)
            return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        var assigned = IsAssignedToCurrentUser(task);
        var manager = await CanManageTaskDetails(task);
        if (!manager && !assigned) return Forbid();

        input.Id = id;
        input.ProjectId = task.ProjectId;
        input.MilestoneId = task.MilestoneId;
        input.BoardPhase = task.BoardPhase;
        input.Priority = task.Priority;
        input.ShowChecklistOnBoard = task.ShowChecklistOnBoard;
        if ((!assigned && !manager) || (ReopensCompletedProjectTask(task, null) && !ModelState.ContainsKey(nameof(input.Status))))
        {
            input.Status = task.Status;
            ModelState.Remove(nameof(input.Status));
        }
        if (ReopensCompletedProjectTask(task, input.Status))
            ModelState.AddModelError(nameof(input.Status), "Reopen the project before reopening this task.");
        if (!manager)
        {
            input.Subject = task.Subject;
            input.AssigneeId = task.AssigneeId;
            input.StartDate = task.StartDate;
            input.EndDate = task.EndDate;
            ModelState.Remove(nameof(input.Subject));
            ModelState.Remove(nameof(input.AssigneeId));
            ModelState.Remove(nameof(input.StartDate));
            ModelState.Remove(nameof(input.EndDate));
        }
        else if (input.AssigneeId.HasValue || task.AssigneeId.HasValue)
        {
            await ValidateAssignee(task.Project!, input);
        }
        // Recheck the schedule and status after discarding values for read-only fields.
        if (ModelState.IsValid)
        {
            foreach (var error in input.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(input)))
                foreach (var field in error.MemberNames)
                    ModelState.AddModelError(field, error.ErrorMessage!);
        }
        if (!ModelState.IsValid)
            return await ShowForm(task.Project!, input, task);

        db.Entry(task).Property(record => record.Version).OriginalValue = input.Version;
        input.Notes = input.Notes?.Trim();
        RecordTaskUpdate(task, input.Status, input.StartDate, input.EndDate, input.Notes);
        if (input.Status != task.Status)
            task.Project!.Version = Guid.NewGuid();
        input.Version = Guid.NewGuid();
        db.Entry(task).CurrentValues.SetValues(input);
        task.AdditionalAssignees.RemoveAll(item => item.UserId == task.AssigneeId);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The task changed. Reopen it before saving."); }
        TempData["Notice"] = "Task changes saved.";
        return fromList ? RedirectToAction(nameof(Index)) : BackToProject(task.ProjectId);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> MoveToPhase(int projectId, int id, int? phase, Guid version)
    {
        var task = await ManagedTasks().Include(item => item.Project).ThenInclude(project => project!.Milestones)
            .SingleOrDefaultAsync(item => item.Id == id && item.ProjectId == projectId);
        if (task is null) return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        var inheritedPhase = task.Project!.Milestones.FirstOrDefault(item => item.Id == task.MilestoneId)?.Phase;
        if (!ModelState.IsValid || phase is not { } destination ||
            (destination == 0 ? inheritedPhase.HasValue : !task.Project.HasBoardPhase(destination)))
            return BadRequest("Choose a phase bucket in this project.");
        if (task.Version != version)
            return Conflict("The task changed. Refresh the board before moving it.");

        task.BoardPhase = destination == 0 ? null : destination;
        task.Version = Guid.NewGuid();
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The task changed. Refresh the board before moving it.");
        }
        TempData["Notice"] = "Task moved.";
        return BackToProject(projectId);
    }

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Assign(int id, bool fromTask = false)
    {
        var task = await ManagedTasks().Include(item => item.Project).Include(item => item.AdditionalAssignees)
            .SingleOrDefaultAsync(item => item.Id == id);
        ViewData["FromTask"] = fromTask;
        return task is null ? NotFound() : TaskWorkPaused(task)
            ? Conflict("This task cannot be changed while its project is deferred or cancelled.") : await ShowAssignment(task);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Assign(int id, int[] assigneeIds, Guid version, bool fromTask = false, int? removeAssigneeId = null)
    {
        ViewData["FromTask"] = fromTask;
        var task = await ManagedTasks().Include(item => item.Project).Include(item => item.AdditionalAssignees)
            .SingleOrDefaultAsync(item => item.Id == id);
        if (task is null) return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        if (task.Version != version)
            return Conflict("The task changed. Reopen it before assigning it.");
        var maxAssignees = task.Project!.TaskAssigneeLimit;
        var existingIds = task.AssignedUserIds.ToHashSet();
        if (removeAssigneeId is int requestedId && !existingIds.Contains(requestedId))
            return NotFound();
        var selected = removeAssigneeId is int removing
            ? task.AssignedUserIds.Where(userId => userId != removing).Distinct().ToArray()
            : assigneeIds.Distinct().ToArray();
        var added = selected.Where(userId => !existingIds.Contains(userId)).ToArray();
        if (selected.Length > maxAssignees && added.Length > 0)
            ModelState.AddModelError("", $"To add someone new, select no more than {maxAssignees} assignees in total.");
        else if (added.Length > 0 && await Assignees(task.Project!).CountAsync(user => added.Contains(user.Id)) != added.Length)
            ModelState.AddModelError("", "Select only eligible assignees.");
        if (!ModelState.IsValid)
            return await ShowAssignment(task, selected);

        if (!existingIds.SetEquals(selected))
        {
            if (task.AssigneeId is not int primary || !selected.Contains(primary))
                task.AssigneeId = selected.Length == 0 ? null : selected[0];
            var additionalIds = selected.Where(userId => userId != task.AssigneeId).ToHashSet();
            task.AdditionalAssignees.RemoveAll(item => !additionalIds.Contains(item.UserId));
            foreach (var userId in additionalIds.Except(task.AdditionalAssignees.Select(item => item.UserId)))
                task.AdditionalAssignees.Add(new ProjectTaskAssignee { TaskId = task.Id, UserId = userId });
            task.Version = Guid.NewGuid();
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                return Conflict("The task changed. Reopen it before assigning it.");
            }
        }
        TempData["Notice"] = removeAssigneeId.HasValue ? "Assignee removed from task." : "Task assignment saved.";
        return fromTask ? RedirectToAction(nameof(Details), new { id }) : BackToProject(task.ProjectId);
    }

    private async Task<IActionResult> ShowAssignment(ProjectTask task, IEnumerable<int>? selectedIds = null)
    {
        var selected = (selectedIds ?? task.AssignedUserIds).ToHashSet();
        var existingIds = task.AssignedUserIds.ToArray();
        var assignees = await Assignees(task.Project!).Union(db.Users.Where(user => existingIds.Contains(user.Id)))
            .OrderBy(user => user.FullName ?? user.UserName).ThenBy(user => user.Id)
            .ToListAsync();
        ViewData["Assignees"] = assignees.Select(user =>
            new SelectListItem(user.AssignmentLabel, user.Id.ToString(), selected.Contains(user.Id))).ToArray();
        return View("Assign", task);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Delete(int id, Guid version, bool fromList = false)
    {
        var task = await ManagedTasks().Include(task => task.Project).SingleOrDefaultAsync(task => task.Id == id);
        if (task == null)
            return NotFound();
        if (task.Status == ProjectTask.DeferredStatus || task.Project!.ProjectStatus is "Completed" or Project.CancelledStatus or Project.DeferredStatus)
            return Conflict("Reopen the project before deleting tasks.");
        if (task.Version != version)
            return Conflict("This task changed. Refresh the page before deleting it.");
        task.Project.Version = Guid.NewGuid();
        if (!int.TryParse(users.GetUserId(User), out var deletedBy)) return Forbid();
        task.DeletedAt = DateTime.UtcNow;
        task.DeletedById = deletedBy;
        task.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The task or project changed. Refresh the page before deleting the task.");
        }
        TempData["Notice"] = "Task deleted.";
        return fromList ? RedirectToAction(nameof(Index)) : BackToProject(task.ProjectId);
    }

    [HttpGet, Authorize(Roles = Role.Manager)]
    public async Task<IActionResult> Deleted(int projectId)
    {
        var project = await RestoreScope().AsNoTracking().SingleOrDefaultAsync(item => item.ProjectID == projectId);
        if (project is null) return NotFound();
        ViewData["Project"] = project;
        return View(await db.Tasks.IgnoreQueryFilters().AsNoTracking()
            .Where(task => task.ProjectId == projectId && task.DeletedAt != null)
            .OrderByDescending(task => task.DeletedAt).ThenByDescending(task => task.Id).ToListAsync());
    }

    [HttpPost, Authorize(Roles = Role.Manager)]
    public async Task<IActionResult> Restore(int id, Guid version)
    {
        var projects = RestoreScope();
        var task = await db.Tasks.IgnoreQueryFilters().Include(item => item.Project).Include(item => item.AdditionalAssignees)
            .SingleOrDefaultAsync(item => item.Id == id && item.DeletedAt != null &&
                projects.Any(project => project.ProjectID == item.ProjectId));
        if (task is null) return NotFound();
        var project = task.Project!;
        if (task.Version != version || project.ProjectStatus is "Completed" or Project.CancelledStatus or Project.DeferredStatus)
            return Conflict("The task or project changed. Refresh the deleted tasks list.");
        task.DeletedAt = null;
        task.DeletedById = null;
        task.Version = Guid.NewGuid();
        project.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The task or project changed. Refresh the deleted tasks list."); }
        TempData["Notice"] = "Task restored to the project board.";
        return BackToProject(task.ProjectId);
    }

    private IQueryable<Project> RestoreScope() => int.TryParse(users.GetUserId(User), out var accountId)
        ? access.For(User).Where(project => project.ManagerID == accountId)
        : db.Projects.Where(project => false);

    private bool IsAssignedToCurrentUser(ProjectTask task) =>
        int.TryParse(users.GetUserId(User), out var id) && task.AssignedUserIds.Contains(id);

    private static bool ReopensCompletedProjectTask(ProjectTask task, string? status) =>
        task.Project?.ProjectStatus == "Completed" && task.Status == ProjectTask.CompletedStatus &&
        status != ProjectTask.CompletedStatus;

    private IQueryable<ProjectTask> VisibleTasks()
    {
        var tasks = access.Browse(User).SelectMany(project => project.Tasks);
        if (!CanManageTask() && int.TryParse(users.GetUserId(User), out var id))
            tasks = tasks.Where(task => task.Project!.ManagerID == id || task.Project.TeamLeadId == id ||
                task.AssigneeId == id || task.AdditionalAssignees.Any(item => item.UserId == id));
        return tasks;
    }

    private IQueryable<ProjectTask> ManagedTasks() => access.EditableProjects(User).SelectMany(project => project.Tasks);

    private IQueryable<User> Assignees(Project project) =>
        db.Users.Where(user => user.Division == project.Division && !user.IsDeactivated);

    private async Task ValidateAssignee(Project project, ProjectTask task)
    {
        if (task.Id != 0 && await db.Tasks.AnyAsync(saved => saved.Id == task.Id && saved.AssigneeId == task.AssigneeId))
            return;
        if (!await Assignees(project).AnyAsync(user => user.Id == task.AssigneeId))
            ModelState.AddModelError(nameof(ProjectTask.AssigneeId), "Select an eligible assignee.");
    }

    private async Task<IActionResult> ShowForm(Project project, ProjectTask task, ProjectTask? saved = null)
    {
        ViewData["TaskProject"] = project;
        ViewData["CanManageTaskFields"] = await access.EditableProjects(User).AnyAsync(item => item.ProjectID == project.ProjectID);
        if (task.Id == 0)
        {
            ViewData["TaskMilestones"] = new SelectList(project.Milestones
                .Where(milestone => milestone.MatchesTaskPhase(task.BoardPhase))
                .OrderBy(milestone => milestone.TargetDate).ThenBy(milestone => milestone.Title),
                nameof(ProjectMilestone.Id), nameof(ProjectMilestone.Title));
        }
        if (task.Id != 0)
        {
            saved ??= task;
            ViewData["CanUpdateTaskStatus"] = (ViewData["CanManageTaskFields"] is true || IsAssignedToCurrentUser(saved)) &&
                !ReopensCompletedProjectTask(saved, null);
            ViewData["SavedTask"] = saved;
            ViewData["SavedAssignee"] = (await db.Users.AsNoTracking()
                .SingleOrDefaultAsync(user => user.Id == saved.AssigneeId))?.AssignmentLabel;
        }
        var savedAssigneeId = saved?.AssigneeId;
        var accounts = await Assignees(project).Union(db.Users.Where(user => user.Id == savedAssigneeId)).AsNoTracking()
            .OrderBy(user => user.FullName ?? user.UserName).ThenBy(user => user.Id).ToListAsync();
        ViewData["Assignees"] = accounts.Select(user => new SelectListItem(user.AssignmentLabel, user.Id.ToString()));
        return View("Edit", task);
    }

    private RedirectToActionResult BackToProject(int id) => RedirectToAction("Details", "Projects", new { id, view = "board" });

    private RedirectToActionResult GoToMilestones(int id, int? boardPhase)
    {
        TempData["Notice"] = boardPhase.HasValue
            ? "Add a milestone for this phase before creating tasks in it."
            : "Add a milestone before creating tasks.";
        return RedirectToAction("Details", "Projects", new { id, view = "milestones" });
    }
}
