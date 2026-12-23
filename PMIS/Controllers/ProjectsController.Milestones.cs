using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class ProjectsController
{
    [HttpGet, SponsorAccess]
    public async Task<IActionResult> EditMilestone(int id, int? milestoneId)
    {
        var project = await MilestoneProject(id);
        if (project is null) return NotFound();
        if (project.ProjectStatus == Project.CancelledStatus) return Conflict("This project was cancelled.");

        var milestone = milestoneId.HasValue
            ? project.Milestones.SingleOrDefault(item => item.Id == milestoneId)
            : new ProjectMilestone { ProjectId = id, TargetDate = DateOnly.FromDateTime(project.EndDate) };
        if (milestone is null) return NotFound();
        if (milestone.WorkStatus is not null || project.ProjectStatus == Project.DeferredStatus)
            return Conflict("Resolve the deferral before editing this milestone.");
        ViewData["Project"] = project;
        await LoadMilestoneOwners(project, milestone.OwnerId);
        return View(milestone);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> EditMilestone(int id, int? milestoneId,
        [Bind("Title,TargetDate,Completed,Version,Phase,OwnerId")] ProjectMilestone input, int[] taskIds)
    {
        var project = await MilestoneProject(id);
        if (project is null) return NotFound();
        if (project.ProjectStatus == Project.CancelledStatus) return Conflict("This project was cancelled.");

        var milestone = milestoneId.HasValue
            ? project.Milestones.SingleOrDefault(item => item.Id == milestoneId)
            : new ProjectMilestone { ProjectId = id };
        if (milestone is null) return NotFound();
        if (milestone.WorkStatus is not null || project.ProjectStatus == Project.DeferredStatus)
            return Conflict("Resolve the deferral before editing this milestone.");
        if (milestoneId.HasValue && milestone.Version != input.Version)
            return Conflict("The milestone changed. Reopen it before saving.");

        var selected = taskIds.ToHashSet();
        var available = project.Tasks.Where(task => task.MilestoneId == null ||
            (milestoneId.HasValue && task.MilestoneId == milestoneId)).ToList();
        if (!selected.IsSubsetOf(available.Select(task => task.Id)))
            ModelState.AddModelError("", "Choose tasks from this project that are available to link.");
        if (input.TargetDate == default)
            ModelState.AddModelError(nameof(input.TargetDate), "Choose a target date.");
        var existingPhase = milestone.Phase;
        var legacyPhase = existingPhase is LifecyclePhase saved && !ProjectLifecycle.IsDeliveryPhase(saved);
        var phase = input.Phase ?? (legacyPhase ? existingPhase : null);
        if (phase is not LifecyclePhase requested ||
            (!ProjectLifecycle.IsDeliveryPhase(requested) && requested != existingPhase))
            ModelState.AddModelError(nameof(input.Phase), "Choose a lifecycle phase.");
        var owners = await LoadMilestoneOwners(project, milestone.OwnerId);
        if (input.OwnerId is int ownerId && !owners.Contains(ownerId))
            ModelState.AddModelError(nameof(input.OwnerId), "Choose an owner who is assigned to this project.");
        if (!ModelState.IsValid)
        {
            ViewData["Project"] = project;
            ViewData["SelectedTasks"] = selected;
            input.ProjectId = id;
            input.Id = milestoneId ?? 0;
            return View(input);
        }

        milestone.Title = input.Title.Trim();
        milestone.TargetDate = input.TargetDate;
        milestone.Phase = phase;
        milestone.OwnerId = input.OwnerId;
        milestone.Completed = selected.Count == 0 && input.Completed;
        milestone.Version = Guid.NewGuid();
        project.Version = Guid.NewGuid();
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            if (!milestoneId.HasValue) db.Milestones.Add(milestone);
            await db.SaveChangesAsync();
            foreach (var task in available)
            {
                int? link = selected.Contains(task.Id) ? milestone.Id : null;
                if (task.MilestoneId == link) continue;
                task.MilestoneId = link;
                task.Version = Guid.NewGuid();
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The milestone or its tasks changed. Reopen it before saving.");
        }
        if (!milestoneId.HasValue)
        {
            TempData["Notice"] = "Milestone added. Use New task on the Board to add work to this milestone.";
            return RedirectToAction(nameof(Details), new { id, view = "board", boardMilestone = milestone.Id });
        }
        TempData["Notice"] = "Milestone saved.";
        return RedirectToAction(nameof(Details), null, new { id, view = "milestones", milestoneId = milestone.Id }, $"milestone-{milestone.Id}");
    }

    private Task<Project?> MilestoneProject(int id) => access.EditableProjects(User)
        .Include(project => project.Milestones).Include(project => project.Tasks).ThenInclude(task => task.AdditionalAssignees)
        .AsSplitQuery().SingleOrDefaultAsync(project => project.ProjectID == id);

    private async Task<HashSet<int>> LoadMilestoneOwners(Project project, int? existingOwnerId)
    {
        var ids = project.Tasks.SelectMany(task => task.AssignedUserIds).Append(project.ManagerID).ToHashSet();
        if (existingOwnerId is int ownerId) ids.Add(ownerId);
        var accounts = await db.Users.AsNoTracking().Where(user => ids.Contains(user.Id))
            .OrderBy(user => user.UserName).Select(user => new { user.Id, user.UserName }).ToListAsync();
        ViewData["MilestoneOwners"] = new SelectList(accounts, "Id", "UserName");
        return accounts.Select(account => account.Id).ToHashSet();
    }
}
