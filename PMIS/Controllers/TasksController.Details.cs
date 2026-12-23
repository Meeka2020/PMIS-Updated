using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PMIS.Data;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class TasksController
{
    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Details(int id)
    {
        var task = await DetailsTask(id, forEditing: false);
        return task is null ? NotFound() : await ShowDetails(task);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> SaveDetails(int id, Guid version, string? status, string? priority,
        DateTime? startDate, DateTime? endDate, int? phase, int? milestoneId, string? notes)
    {
        var task = await DetailsTask(id);
        if (task is null) return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        if (task.Version != version) return Conflict("The task changed. Reopen it before saving.");

        var manager = await CanManageTaskDetails(task);
        if (!manager && !IsTaskLead(task) && !IsAssignedToCurrentUser(task)) return Forbid();
        if (status is null && ReopensCompletedProjectTask(task, null))
            status = task.Status;
        if (!ProjectTask.Statuses.Contains(status))
            ModelState.AddModelError("", "Choose a valid status.");
        if (ReopensCompletedProjectTask(task, status))
            ModelState.AddModelError("", "Reopen the project before reopening this task.");
        if (!manager)
        {
            ModelState.Remove(nameof(startDate));
            ModelState.Remove(nameof(endDate));
        }
        else if (startDate is null || endDate is null || endDate.Value.Date < startDate.Value.Date)
        {
            ModelState.AddModelError("", "Enter a due date on or after the start date.");
        }
        if ((manager || priority is not null) && !ProjectTask.Priorities.Contains(priority))
            ModelState.AddModelError("", "Choose a priority.");
        if (manager)
        {
            if (phase.HasValue && !task.Project!.HasBoardPhase(phase.Value) && phase != task.BoardPhase)
                ModelState.AddModelError("", "Choose a bucket from this project.");
            if (milestoneId.HasValue && !task.Project!.Milestones.Any(item => item.Id == milestoneId))
                ModelState.AddModelError("", "Choose a milestone from this project.");
        }
        if (notes?.Length > 4000)
            ModelState.AddModelError("", "Keep task notes within 4,000 characters.");
        if (!ModelState.IsValid) return await ShowDetails(task);

        var newStart = manager ? startDate!.Value.Date : task.StartDate;
        var newEnd = manager ? endDate!.Value.Date : task.EndDate;
        notes = ModelState.ContainsKey(nameof(notes)) ? notes?.Trim() : task.Notes;
        RecordTaskUpdate(task, status!, newStart, newEnd, notes);
        if (task.Status != status)
        {
            task.Status = status!;
            task.Project!.Version = Guid.NewGuid();
        }
        if (manager)
        {
            task.BoardPhase = phase;
            task.MilestoneId = milestoneId;
        }
        if (priority is not null)
            task.Priority = priority;
        task.StartDate = newStart;
        task.EndDate = newEnd;
        task.Notes = notes;
        task.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The task changed. Reopen it before saving."); }
        TempData["Notice"] = "Task details saved.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> UpdateChecklist(int id, string operation, int? itemId, string? text, bool completed, bool showOnBoard)
    {
        var task = await DetailsTask(id);
        if (task is null) return NotFound();
        if (!IsAssignedToCurrentUser(task) && !IsTaskLead(task) && !await CanManageTaskDetails(task)) return Forbid();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        var items = task.Checklist.OrderBy(item => item.Position).ThenBy(item => item.Id).ToList();
        var index = items.FindIndex(item => item.Id == itemId);
        if (operation == "visibility")
        {
            task.ShowChecklistOnBoard = showOnBoard;
        }
        else if (operation == "add")
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > 200)
                return BadRequest("Enter a checklist item up to 200 characters.");
            if (itemId.HasValue && index < 0) return NotFound();
            var item = new TaskChecklistItem { Text = text };
            task.Checklist.Add(item);
            items.Insert(index < 0 ? items.Count : index + 1, item);
            for (var i = 0; i < items.Count; i++) items[i].Position = i;
        }
        else
        {
            if (index < 0) return NotFound();
            var item = items[index];
            if (operation == "toggle") item.Completed = completed;
            else if (operation == "remove") db.Remove(item);
            else if (operation is "up" or "down")
            {
                var target = index + (operation == "up" ? -1 : 1);
                if (target < 0 || target >= items.Count) return BadRequest();
                (items[index], items[target]) = (items[target], items[index]);
                for (var i = 0; i < items.Count; i++) items[i].Position = i;
            }
            else return BadRequest();
        }
        task.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The checklist changed. Refresh the task and try again."); }
        return RedirectToAction(nameof(Details), null, new { id }, "task-checklist");
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> AddComment(int id, string? text)
    {
        if (!int.TryParse(users.GetUserId(User), out var authorId)) return Forbid();
        var task = await DetailsTask(id, forEditing: false);
        if (task is null) return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        var publish = IsDiscussionProjectManager(task, authorId);
        if (!publish && !CanSendDiscussionUpdate(task)) return NotFound();
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 2000)
        {
            ViewData["DiscussionDraft"] = text;
            ModelState.AddModelError(nameof(text), "Enter a discussion message of up to 2,000 characters.");
            return await ShowDetails(task);
        }
        db.Add(new TaskComment
        {
            TaskId = id, AuthorId = authorId, CreatedAt = DateTime.UtcNow, Text = text, IsPrivateUpdate = !publish
        });
        await db.SaveChangesAsync();
        TempData["Notice"] = publish ? "Discussion published to the project team." : "Progress update sent to the Project Manager.";
        return RedirectToAction(nameof(Details), null, new { id }, "task-discussion");
    }

    [HttpPost, Authorize(Roles = Role.ProjectRoles)]
    public async Task<IActionResult> SubmitDeliverable(int id, string? evidence)
    {
        var task = await DetailsTask(id);
        if (task is null) return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        if (!IsAssignedToCurrentUser(task) || !int.TryParse(users.GetUserId(User), out var authorId)) return Forbid();
        if (Role.IsTaskContributor(User) && !(await ReadTaskPermissions()).TeamCanSubmitDeliverables) return Forbid();
        evidence = evidence?.Trim();
        if (string.IsNullOrEmpty(evidence) || evidence.Length > 2000)
        {
            TempData["Error"] = "Enter a deliverable summary or document reference of up to 2,000 characters.";
            return RedirectToAction(nameof(Details), null, new { id }, "task-delivery");
        }
        db.Add(new TaskComment { TaskId = id, AuthorId = authorId, CreatedAt = DateTime.UtcNow, Text = evidence, IsDeliverable = true });
        await db.SaveChangesAsync();
        TempData["Notice"] = "Deliverable submitted.";
        return RedirectToAction(nameof(Details), null, new { id }, "task-delivery");
    }

    [HttpPost, Authorize(Roles = Role.ProjectRoles)]
    public async Task<IActionResult> LogTaskIssue(int id, string? title, string? description)
    {
        var task = await DetailsTask(id);
        if (task is null) return NotFound();
        if (TaskWorkPaused(task)) return Conflict("This task cannot be changed while its project is deferred or cancelled.");
        if (!int.TryParse(users.GetUserId(User), out var reporterId) ||
            (!IsAssignedToCurrentUser(task) && task.Project!.ManagerID != reporterId)) return Forbid();
        if (!await access.ReportingProjects(User).AnyAsync(project => project.ProjectID == task.ProjectId)) return Forbid();
        if (Role.IsTaskContributor(User) && !(await ReadTaskPermissions()).TeamCanLogTaskIssues) return Forbid();
        title = title?.Trim();
        description = description?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > 200 || string.IsNullOrEmpty(description) || description.Length > 4000)
        {
            TempData["Error"] = "Enter an issue title and description within the stated limits.";
            return RedirectToAction(nameof(Details), null, new { id }, "task-delivery");
        }
        var manager = await db.Users.Where(user => user.Id == task.Project!.ManagerID)
            .Select(user => user.UserName).SingleOrDefaultAsync();
        var now = DateTime.UtcNow;
        var issue = new ProjectIssue
        {
            ProjectId = task.ProjectId, ReportedById = reporterId, SourceTaskId = task.Id, Title = title, Description = description,
            Impact = $"Reported against TASK-{task.Id:D3} · {task.Subject}",
            Owner = string.IsNullOrEmpty(manager) ? "Project Manager" : manager[..Math.Min(manager.Length, 100)],
            DueDate = task.EndDate.Date, ReportedAt = now, Severity = IssueSeverity.Medium, Status = IssueStatus.Open,
            History = [new IssueUpdate { Author = User.Identity?.Name ?? "PMIS", PostedAt = now, Note = $"Issue reported from TASK-{task.Id:D3}." }]
        };
        db.ProjectIssues.Add(issue);
        await db.SaveChangesAsync();
        TempData["Notice"] = "Issue logged in the project Issue Register.";
        return RedirectToAction("Issues", "Portfolio", new { mine = true }, $"issue-{issue.Id}");
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> DeleteComment(int id, int commentId)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var managed = access.EditableProjects(User);
        var deleted = await DiscussionTasks(accountId).Where(task => task.Id == id && task.Status != ProjectTask.CancelledStatus &&
                task.Status != ProjectTask.DeferredStatus && task.Project!.ProjectStatus != Project.DeferredStatus)
            .SelectMany(task => task.Comments.Where(comment => comment.Id == commentId && !comment.IsDeliverable &&
                (comment.AuthorId == accountId || managed.Any(project => project.ProjectID == task.ProjectId) &&
                    (!comment.IsPrivateUpdate || task.Project!.ManagerID == accountId))))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(comment => comment.DeletedAt, DateTime.UtcNow)
                .SetProperty(comment => comment.DeletedById, accountId));
        if (deleted == 0) return NotFound();
        TempData["Notice"] = "Message deleted.";
        return RedirectToAction(nameof(Details), null, new { id }, "task-discussion");
    }

    private static bool TaskWorkPaused(ProjectTask task) =>
        task.Status is ProjectTask.CancelledStatus or ProjectTask.DeferredStatus || task.Project!.ProjectStatus == Project.DeferredStatus;

    private bool CanManageTask() => Role.DepartmentManagers.Split(',').Any(User.IsInRole);

    private static bool IsDiscussionProjectManager(ProjectTask task, int accountId) =>
        task.Project!.ManagerID == accountId;

    private bool CanSendDiscussionUpdate(ProjectTask task) => IsAssignedToCurrentUser(task);

    private bool IsTaskLead(ProjectTask task) =>
        int.TryParse(users.GetUserId(User), out var id) && task.Project?.TeamLeadId == id;

    private Task<bool> CanManageTaskDetails(ProjectTask task) =>
        access.EditableProjects(User).AnyAsync(project => project.ProjectID == task.ProjectId);

    private IQueryable<ProjectTask> DiscussionTasks(int accountId)
    {
        var managed = access.EditableProjects(User);
        return access.Browse(User).Where(project => managed.Any(item => item.ProjectID == project.ProjectID) ||
            project.TeamLeadId == accountId || project.Tasks.Any(task =>
                task.AssigneeId == accountId || task.AdditionalAssignees.Any(item => item.UserId == accountId)))
            .SelectMany(project => project.Tasks);
    }

    private Task<ProjectTask?> DetailsTask(int id, bool forEditing = true)
    {
        var tasks = access.Browse(User).SelectMany(project => project.Tasks);
        if (forEditing && int.TryParse(users.GetUserId(User), out var accountId))
        {
            var editable = access.EditableProjects(User);
            tasks = tasks.Where(task => editable.Any(project => project.ProjectID == task.ProjectId) ||
                task.Project!.TeamLeadId == accountId ||
                task.AssigneeId == accountId || task.AdditionalAssignees.Any(assignee => assignee.UserId == accountId));
        }
        return tasks.Include(task => task.Project).ThenInclude(project => project!.Milestones)
            .Include(task => task.AdditionalAssignees).Include(task => task.Checklist)
            .AsSplitQuery().SingleOrDefaultAsync(task => task.Id == id);
    }

    private async Task<IActionResult> ShowDetails(ProjectTask task)
    {
        var manager = await CanManageTaskDetails(task);
        var assigned = IsAssignedToCurrentUser(task);
        var canReadUpdates = manager || assigned || IsTaskLead(task);
        ViewData["CanReadTaskUpdates"] = canReadUpdates;
        var viewerId = int.TryParse(users.GetUserId(User), out var accountId) ? accountId : 0;
        var projectMember = assigned || (!manager && viewerId != 0 &&
            await DiscussionTasks(viewerId).AnyAsync(item => item.Id == task.Id));
        var canDiscuss = manager || projectMember || IsTaskLead(task);
        var projectManager = IsDiscussionProjectManager(task, viewerId);
        ViewData["CanViewTaskDiscussion"] = canDiscuss;
        ViewData["CanPublishDiscussion"] = projectManager && !TaskWorkPaused(task);
        ViewData["CanSendDiscussionUpdate"] = !TaskWorkPaused(task) && CanSendDiscussionUpdate(task);
        var messages = await db.Set<TaskComment>().AsNoTracking()
            .Where(comment => comment.TaskId == task.Id && (comment.IsDeliverable
                ? canReadUpdates
                : canDiscuss && (!comment.IsPrivateUpdate || projectManager || comment.AuthorId == viewerId)))
            .OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id).ToListAsync();
        ViewData["TaskMessages"] = messages;
        var updates = projectManager
            ? await db.TaskWorkUpdates.AsNoTracking()
                .Where(update => update.TaskId == task.Id && update.NoteAudience == null)
                .OrderByDescending(update => update.CreatedAt).ThenByDescending(update => update.Id).ToListAsync()
            : new List<TaskWorkUpdate>();
        ViewData["ManagerTaskUpdates"] = updates;
        var accountIds = task.AssignedUserIds.Concat(messages.Select(comment => comment.AuthorId))
            .Concat(updates.Select(update => update.AuthorId)).Distinct().ToArray();
        var accounts = await db.Users.AsNoTracking().Where(user => accountIds.Contains(user.Id)).ToListAsync();
        ViewData["Names"] = accounts.ToDictionary(user => user.Id, user => user.UserName);
        ViewData["CanManage"] = manager && !TaskWorkPaused(task);
        ViewData["CanManageTaskActions"] = manager && !TaskWorkPaused(task);
        ViewData["CanEditTask"] = canReadUpdates && !TaskWorkPaused(task);
        ViewData["CanSetStatus"] = canReadUpdates && !TaskWorkPaused(task) && !ReopensCompletedProjectTask(task, null);
        var permissions = Role.IsTaskContributor(User) && (assigned || task.Project!.ManagerID == viewerId)
            ? await ReadTaskPermissions() : null;
        var hasWorkRole = Role.ProjectRoles.Split(',').Any(User.IsInRole);
        ViewData["CanSubmitDeliverable"] = hasWorkRole && assigned && !TaskWorkPaused(task) && (permissions?.TeamCanSubmitDeliverables ?? true);
        var canReport = hasWorkRole && viewerId != 0 && (assigned || task.Project!.ManagerID == viewerId) && !TaskWorkPaused(task) &&
            await access.ReportingProjects(User).AnyAsync(project => project.ProjectID == task.ProjectId) &&
            task.Project!.ProjectStatus is "Upcoming" or "Active" or "Delayed";
        ViewData["CanRecordTaskRisk"] = canReport;
        ViewData["CanLogTaskIssue"] = canReport && (permissions?.TeamCanLogTaskIssues ?? true);
        if (viewerId != 0 && (assigned || projectManager))
        {
            var deferrals = db.ProjectDecisions.AsNoTracking()
                .Where(item => item.ProjectId == task.ProjectId && item.Kind == ProjectDecisionKind.TaskDeferral && item.TargetId == task.Id);
            ViewData["TaskDeferral"] = await deferrals.OrderByDescending(item => item.Id).FirstOrDefaultAsync();
            ViewData["TaskOverdueAtDeferral"] = await deferrals.AnyAsync(item => item.Status == ProjectDecision.Approved && item.WasOverdue);
            ViewData["CanOpenTaskDeferral"] = (projectManager || Role.IsTaskContributor(User) && assigned) &&
                (task.Status != ProjectTask.CompletedStatus || ViewData["TaskDeferral"] is not null);
        }
        return View(nameof(Details), task);
    }

    private void RecordTaskUpdate(ProjectTask task, string status, DateTime start, DateTime end, string? notes)
    {
        if (!int.TryParse(users.GetUserId(User), out var author)) return;
        var changes = new List<string>();
        if (task.Status != status) changes.Add($"Status: {task.Status} → {status}");
        if (task.StartDate.Date != start.Date) changes.Add($"Start date: {task.StartDate:dd MMM yyyy} → {start:dd MMM yyyy}");
        if (task.EndDate.Date != end.Date) changes.Add($"End date: {task.EndDate:dd MMM yyyy} → {end:dd MMM yyyy}");
        var noteChanged = (task.Notes?.Trim() ?? "") != (notes ?? "");
        if (noteChanged && string.IsNullOrEmpty(notes)) changes.Add("Task notes cleared");
        if (changes.Count == 0 && !noteChanged) return;

        db.TaskWorkUpdates.Add(new TaskWorkUpdate
        {
            TaskId = task.Id, AuthorId = author, CreatedAt = DateTime.UtcNow,
            Changes = changes.Count > 0 ? string.Join(" · ", changes) : null,
            Note = noteChanged ? notes : null
        });
    }

    private Task<WorkspaceSettings> ReadTaskPermissions() => db.WorkspaceSettings.AsNoTracking()
        .SingleAsync(settings => settings.Id == WorkspaceSettings.WorkspaceId);
}
