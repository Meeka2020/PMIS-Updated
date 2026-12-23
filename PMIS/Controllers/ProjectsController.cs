using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using System.Text.Json;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;

namespace PMIS.Controllers;

[Authorize]
public partial class ProjectsController(PMISDbContext db, ProjectAccess access, UserManager<User> users) : Controller
{
    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Index(string? search, string? status, string? division, int page = 1,
        bool assignedOnly = false, int milestonePage = 1)
    {
        const int pageSize = 5;
        var viewerId = int.TryParse(users.GetUserId(User), out var accountId) ? accountId : (int?)null;
        var projects = (assignedOnly && viewerId is int assignedAccount
            ? access.AssignedProjects(assignedAccount) : access.Browse(User)).AsNoTracking();
        ViewData["AssignedOnly"] = assignedOnly;
        var divisions = await projects.Select(project => project.Division).Distinct().OrderBy(name => name).ToListAsync();
        search = search?.Trim() ?? "";
        if (!string.IsNullOrWhiteSpace(search))
            projects = projects.Where(project => project.ProjectName.Contains(search) || project.ProjectCode.Contains(search) ||
                (project.Description != null && project.Description.Contains(search)));
        if (!string.IsNullOrWhiteSpace(division))
            projects = projects.Where(project => project.Division == division);
        if (status == "Upcoming" && User.IsInRole(Role.Staff) && !Role.DepartmentManagers.Split(',').Any(User.IsInRole))
        {
            ViewData["UpcomingProjectMilestones"] = await projects.UpcomingMilestonesAsync(DateTime.Today);
            ViewData["UpcomingMilestonePage"] = milestonePage;
        }
        if (status == Project.DeferredStatus && int.TryParse(users.GetUserId(User), out var managerId) &&
            Role.DepartmentManagers.Split(',').Any(User.IsInRole))
        {
            var managed = projects.Where(project => project.ManagerID == managerId);
            var deferrals = await db.ProjectDecisions.AsNoTracking().Include(item => item.Project)
                .Where(item => managed.Any(project => project.ProjectID == item.ProjectId && project.ProjectStatus != Project.CancelledStatus) &&
                    (item.Kind == ProjectDecisionKind.Deferral || item.Kind == ProjectDecisionKind.TaskDeferral ||
                     item.Kind == ProjectDecisionKind.MilestoneDeferral) &&
                    (item.Status == ProjectDecision.Submitted || item.Status == ProjectDecision.Approved && item.ResolvedAt == null))
                .OrderByDescending(item => item.Status == ProjectDecision.Submitted)
                .ThenBy(item => item.ReviewDate).ThenByDescending(item => item.Id).ToListAsync();
            ViewData["ProjectDirectoryDeferrals"] = deferrals;
            ViewData["DecisionParticipants"] = await DecisionParticipants(deferrals);
        }
        var scheduleStatus = PortfolioDisplay.ScheduleStatusOn(DateTime.Today);
        var counts = await projects.GroupBy(scheduleStatus)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Status, row => row.Count);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var matchesStatus = Expression.Equal(scheduleStatus.Body, Expression.Constant(status));
            projects = projects.Where(Expression.Lambda<Func<Project, bool>>(matchesStatus, scheduleStatus.Parameters));
        }

        var total = await projects.CountAsync();
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var records = await projects.OrderBy(project => project.ProjectCode).ThenBy(project => project.ProjectID)
            .Skip((page - 1) * pageSize).Take(pageSize).Summaries().ToListAsync();
        var getScheduleStatus = scheduleStatus.Compile();
        records = records.Select(item => item with { ScheduleStatus = getScheduleStatus(item.Project) }).ToList();
        if (viewerId is int viewer)
        {
            var ids = records.Select(item => item.Project.ProjectID).ToArray();
            ViewData["SponsoredProjectIds"] = (await access.SponsoredProjects(viewer)
                .Where(project => ids.Contains(project.ProjectID)).Select(project => project.ProjectID).ToListAsync()).ToHashSet();
            ViewData["TeamProjectIds"] = (await db.Projects.Where(project => ids.Contains(project.ProjectID) &&
                (project.Milestones.Any(milestone => milestone.OwnerId == viewer) ||
                 project.Tasks.Any(task => task.AssigneeId == viewer || task.AdditionalAssignees.Any(item => item.UserId == viewer))))
                .Select(project => project.ProjectID).ToListAsync()).ToHashSet();
        }
        return View(new ProjectIndexViewModel(records, divisions, counts, search, division, status, page, pageSize, total));
    }

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Details(int id, string? view, int? taskId, string? search, int? assignee, string? milestoneStatus, string? milestoneDisplay, int? boardMilestone, LifecyclePhase? phase,
        int milestonePage = 1, int? milestoneId = null)
    {
        var project = await access.Browse(User).AsNoTracking().Include(project => project.Tasks).ThenInclude(task => task.AdditionalAssignees)
            .Include(project => project.Tasks).ThenInclude(task => task.Checklist)
            .Include(project => project.Updates).Include(project => project.Milestones)
            .AsSplitQuery().SingleOrDefaultAsync(project => project.ProjectID == id);
        if (project == null)
            return NotFound();

        var accountIds = project.Tasks.SelectMany(task => task.AssignedUserIds).Append(project.ManagerID)
            .Concat(project.TeamLeadId is int leadId ? new[] { leadId } : []).Distinct().ToArray();
        ViewData["Names"] = await db.Users.Where(user => accountIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.UserName);
        var hasViewer = int.TryParse(users.GetUserId(User), out var viewerId);
        ViewData["View"] = view switch
        {
            "overview" or "lifecycle" => "lifecycle",
            "roadmap" or "milestones" => "milestones",
            "updates" => "updates",
            null or "" when hasViewer && project.ManagerID == viewerId && taskId is null &&
                boardMilestone is null && assignee is null && string.IsNullOrWhiteSpace(search) => "milestones",
            _ => "board"
        };
        ViewData["Phase"] = phase is { } selectedPhase && ProjectLifecycle.IsDeliveryPhase(selectedPhase)
            ? selectedPhase : LifecyclePhase.Execution;
        if (ViewData["View"] as string == "lifecycle")
        {
            var activePhase = (LifecyclePhase)ViewData["Phase"]!;
            ViewData["PhaseReviewStatus"] = await db.PhaseReviews
                .Where(review => review.ProjectId == id && review.Phase == activePhase)
                .OrderByDescending(review => review.Id).Select(review => review.Status).FirstOrDefaultAsync();
        }
        ViewData["Search"] = search?.Trim();
        ViewData["Assignee"] = assignee;
        ViewData["BoardMilestone"] = boardMilestone == 0 || project.Milestones.Any(m => m.Id == boardMilestone)
            ? boardMilestone : null;
        ViewData["MilestoneStatus"] = milestoneStatus;
        ViewData["MilestoneDisplay"] = milestoneDisplay;
        ViewData["MilestonePage"] = milestonePage;
        ViewData["FocusedMilestoneId"] = milestoneId;
        ViewData["Task"] = project.Tasks.SingleOrDefault(task => task.Id == taskId);
        if (hasViewer)
        {
            ViewData["CanEditProjectDetails"] = await access.EditableProjects(User).AnyAsync(item => item.ProjectID == id);
            ViewData["CanManageProjectBoard"] = ViewData["CanEditProjectDetails"];
            ViewData["IsAssignedSponsor"] = await access.SponsoredProjects(viewerId).AnyAsync(item => item.ProjectID == id);
        }
        ViewData["CharterStatus"] = await db.ProjectCharters.Where(charter => charter.ProjectId == id)
            .Select(charter => charter.Status).SingleOrDefaultAsync();
        if (project.ProjectStatus == Project.CancelledStatus)
            ViewData["CancellationReason"] = await db.ProjectDecisions.Where(item => item.ProjectId == id &&
                (item.Kind == ProjectDecisionKind.Extension || item.Kind == ProjectDecisionKind.Cancellation) &&
                item.Status == ProjectDecision.Cancelled).OrderByDescending(item => item.DecidedAt)
                .Select(item => item.DecisionReason).FirstOrDefaultAsync();
        ViewData["ProjectDeferral"] = await db.ProjectDecisions.AsNoTracking().Where(item => item.ProjectId == id &&
            item.Kind == ProjectDecisionKind.Deferral).OrderByDescending(item => item.Id).FirstOrDefaultAsync();
        if (project.ProjectStatus == Project.DeferredStatus)
            ViewData["ActiveProjectDeferral"] = await db.ProjectDecisions.AsNoTracking().Where(item => item.ProjectId == id &&
                item.Kind == ProjectDecisionKind.Deferral && item.Status == ProjectDecision.Approved && item.ResolvedAt == null)
                .OrderByDescending(item => item.Id).FirstOrDefaultAsync();
        if (ViewData["View"] as string == "milestones")
        {
            await LoadMilestoneDateRequests(project);
            var deferrals = await db.ProjectDecisions.AsNoTracking().Where(item => item.ProjectId == id &&
                item.Kind == ProjectDecisionKind.MilestoneDeferral).OrderByDescending(item => item.Id).ToListAsync();
            ViewData["MilestoneDeferrals"] = deferrals.DistinctBy(item => item.TargetId).ToDictionary(item => item.TargetId);
            ViewData["MilestonesOverdueAtDeferral"] = deferrals.Where(item => item.Status == ProjectDecision.Approved && item.WasOverdue)
                .Select(item => item.TargetId).ToHashSet();
        }
        return View(project);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> AddBoardBucket(int id, string? phaseName)
    {
        var project = await BoardProject(id);
        if (project is null) return NotFound();
        phaseName = phaseName?.Trim();
        if (string.IsNullOrEmpty(phaseName) || phaseName.Length > 80)
        {
            TempData["Notice"] = "Enter a phase name between 1 and 80 characters.";
            return RedirectToAction(nameof(Details), new { id, view = "board" });
        }

        var layout = project.GetBucketLayout();
        var order = project.GetBoardPhases().ToList();
        var names = project.GetBoardPhaseNames();
        var options = HttpContext.RequestServices
            .GetRequiredService<Microsoft.AspNetCore.Mvc.ModelBinding.IModelMetadataProvider>()
            .GetMetadataForType(typeof(LifecyclePhase)).EnumGroupedDisplayNamesAndValues!;
        if (order.Any(phase => string.Equals(names.GetValueOrDefault(phase) ??
            options.FirstOrDefault(option => option.Value == phase.ToString()).Key.Name,
            phaseName, StringComparison.OrdinalIgnoreCase)))
        {
            TempData["Notice"] = "A phase bucket already has that name.";
            return RedirectToAction(nameof(Details), new { id, view = "board" });
        }

        var standardPhase = options.FirstOrDefault(option =>
            string.Equals(option.Key.Name, phaseName, StringComparison.OrdinalIgnoreCase));
        var selected = int.TryParse(standardPhase.Value, out var standardId) && !order.Contains(standardId)
            ? standardId : Math.Max(99, names.Keys.DefaultIfEmpty().Max()) + 1;
        names[selected] = phaseName;
        project.BoardPhaseNames = JsonSerializer.Serialize(names.ToDictionary(entry => (LifecyclePhase)entry.Key, entry => entry.Value));
        order.Add(selected);
        layout.Hidden.Remove(selected);
        if (Enum.IsDefined((LifecyclePhase)selected))
            project.BoardPhaseMask |= 1 << selected;
        project.BoardPhaseLayout = JsonSerializer.Serialize(layout with { Order = order });
        return await SaveBoardSettings(project, "Phase added.");
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> RenameBoardBucket(int id, int phase, string? bucketName)
    {
        var project = await access.EditableProjects(User).Include(item => item.Milestones)
            .SingleOrDefaultAsync(item => item.ProjectID == id);
        if (project is null) return NotFound();
        if (!ModelState.IsValid || !project.HasBoardPhase(phase))
            return BadRequest("Choose a phase bucket in this project.");

        bucketName = bucketName?.Trim();
        if (string.IsNullOrEmpty(bucketName) || bucketName.Length > 80)
            return BadRequest("Enter a bucket name between 1 and 80 characters.");

        var names = project.GetBoardPhaseNames();
        names[phase] = bucketName;
        project.BoardPhaseNames = JsonSerializer.Serialize(names.ToDictionary(entry => (LifecyclePhase)entry.Key, entry => entry.Value));
        return await SaveBoardSettings(project, "Bucket renamed.");
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> ChangeBoardBucket(int id, int phase, string operation, int? targetPhase)
    {
        var project = await access.EditableProjects(User).Include(item => item.Milestones).Include(item => item.Tasks)
            .AsSplitQuery().SingleOrDefaultAsync(item => item.ProjectID == id);
        if (project is null) return NotFound();
        var orderedPhases = project.GetBoardPhases().ToList();
        var index = orderedPhases.IndexOf(phase);
        if (!ModelState.IsValid || index < 0)
            return BadRequest("Choose a phase bucket in this project.");

        var layout = project.GetBucketLayout();
        var target = operation switch
        {
            "left" => index - 1,
            "right" => index + 1,
            "drag" when targetPhase is { } destination => orderedPhases.IndexOf(destination),
            _ => -1
        };
        if (target < 0 || target >= orderedPhases.Count)
            return BadRequest("There is no bucket in that direction.");
        orderedPhases.RemoveAt(index);
        orderedPhases.Insert(target, phase);
        project.BoardPhaseLayout = JsonSerializer.Serialize(layout with { Order = orderedPhases });
        return await SaveBoardSettings(project, "Bucket moved.");
    }

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> DeleteBoardBucket(int id, int phase)
    {
        var project = await BoardProject(id);
        if (project is null || !project.GetBoardPhases().Contains(phase)) return NotFound();
        return ShowDeleteBucket(project, phase);
    }

    [HttpPost, ActionName(nameof(DeleteBoardBucket)), SponsorAccess]
    public async Task<IActionResult> ConfirmDeleteBoardBucket(int id, int phase, int? destination)
    {
        var project = await BoardProject(id);
        if (project is null || !project.GetBoardPhases().Contains(phase)) return NotFound();

        var tasks = project.Tasks.Where(task => project.GetTaskBoardPhase(task) == phase).ToArray();
        if (tasks.Length > 0 && (destination is not { } target || target == phase ||
                                 !project.GetBoardPhases().Contains(target)))
            ModelState.AddModelError(nameof(destination), "Choose a different bucket for the tasks.");
        if (!ModelState.IsValid)
            return ShowDeleteBucket(project, phase);

        foreach (var task in tasks)
        {
            task.BoardPhase = destination;
            task.Version = Guid.NewGuid();
        }
        var layout = project.GetBucketLayout();
        layout.Hidden.Add(phase);
        project.BoardPhaseLayout = JsonSerializer.Serialize(layout);
        return await SaveBoardSettings(project, "Bucket deleted.");
    }

    private Task<Project?> BoardProject(int id) => access.EditableProjects(User)
        .Include(item => item.Milestones).Include(item => item.Tasks)
        .AsSplitQuery().SingleOrDefaultAsync(item => item.ProjectID == id && item.ProjectStatus != Project.CancelledStatus &&
            item.ProjectStatus != Project.DeferredStatus);

    private IActionResult ShowDeleteBucket(Project project, int phase)
    {
        ViewData["Phase"] = phase;
        return View(nameof(DeleteBoardBucket), project);
    }

    private async Task<IActionResult> SaveBoardSettings(Project project, string notice)
    {
        project.Version = Guid.NewGuid();
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The project changed. Refresh the board before changing its buckets.");
        }
        TempData["Notice"] = notice;
        return RedirectToAction(nameof(Details), new { id = project.ProjectID, view = "board" });
    }

    [Authorize(Roles = Role.PortfolioReportRoles)]
    public async Task<IActionResult> Report(int page = 1, int libraryPage = 1, bool printAll = false)
    {
        const int pageSize = 5;
        var hasManagerAccess = Role.DepartmentManagers.Split(',').Any(User.IsInRole);
        ViewData["CanOpenReportSources"] = hasManagerAccess;
        ViewData["ReportPageSize"] = pageSize;
        ViewData["RequestedLibraryPage"] = libraryPage;
        var visible = access.For(User);
        if (!hasManagerAccess && int.TryParse(users.GetUserId(User), out var accountId))
            visible = access.InFormation(accountId);

        var ordered = visible.AsNoTracking().OrderBy(project => project.Division)
            .ThenBy(project => project.ProjectName).ThenBy(project => project.ProjectID);
        var totals = await visible.GroupBy(project => project.Division)
            .Select(group => new { Division = group.Key, Count = group.Count(), Budget = group.Sum(project => project.Budget) })
            .ToDictionaryAsync(group => group.Division, group => (group.Count, group.Budget), StringComparer.OrdinalIgnoreCase);
        var statuses = await visible.GroupBy(project => project.ProjectStatus)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Status, group => group.Count, StringComparer.OrdinalIgnoreCase);
        var total = totals.Values.Sum(item => item.Count);
        var pageCount = Math.Max(1, (int)Math.Ceiling((double)total / pageSize));
        page = printAll ? 1 : Math.Clamp(page, 1, pageCount);
        ViewData["ReportPage"] = page;
        ViewData["ReportTotal"] = total;
        ViewData["FormationTotals"] = totals;
        ViewData["ReportStatuses"] = statuses;
        ViewData["PrintAll"] = printAll;
        var rows = printAll ? ordered.AsQueryable() : ordered.Skip((page - 1) * pageSize).Take(pageSize);
        var projects = await rows.Include(project => project.Tasks).AsSplitQuery().ToListAsync();
        return View(projects);
    }

    [HttpGet, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> Create()
    {
        var account = await users.GetUserAsync(User);
        if (account == null)
            return Challenge();
        await LoadProjectOptions(account.Division);
        return View(new Project
        {
            Division = account.Division ?? "",
            StartDate = DateTime.Today,
            EndDate = DateTime.Today,
            TaskAssigneeLimit = await DefaultTaskAssigneeLimit(),
            ProjectStatus = ProjectCharter.Draft
        });
    }

    [HttpPost]
    [Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> Create(
        [Bind("ProjectCode,ProjectName,Description,StartDate,EndDate,ManagerID,TeamLeadId,Division,Unit,Category,Team,Budget")] Project project)
    {
        var account = await users.GetUserAsync(User);
        if (account == null)
            return Challenge();
        project.ProjectStatus = ProjectCharter.Draft;
        project.TaskAssigneeLimit = await DefaultTaskAssigneeLimit();
        await ValidateProject(project, account, null);
        if (ModelState.IsValid)
        {
            project.CreatedBy = account.Id;
            project.CreatedDate = DateTime.UtcNow;
            db.ProjectCharters.Add(new ProjectCharter { Project = project });
            if (await SaveProject(project))
            {
                TempData["Notice"] = "Draft project saved. Prepare the charter for sponsor review.";
                return RedirectToAction(nameof(Charter), new { id = project.ProjectID });
            }
        }
        await LoadProjectOptions(account.Division);
        return View(project);
    }

    private Task<int> DefaultTaskAssigneeLimit() => db.WorkspaceSettings
        .Where(settings => settings.Id == WorkspaceSettings.WorkspaceId)
        .Select(settings => settings.DefaultTaskAssigneeLimit).SingleAsync();

    [HttpGet, SponsorAccess]
    public async Task<IActionResult> Edit(int id)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var project = await access.EditableProjects(User).AsNoTracking().Include(project => project.Tasks)
            .SingleOrDefaultAsync(project => project.ProjectID == id);
        if (project == null)
            return NotFound();
        if (project.ProjectStatus == Project.CancelledStatus)
            return Conflict("This project was cancelled.");
        ViewData["CharterStatus"] = await db.ProjectCharters.Where(charter => charter.ProjectId == id)
            .Select(charter => charter.Status).SingleOrDefaultAsync();
        await LoadProjectOptions(null, project.Division);
        return View(project);
    }

    [HttpPost, SponsorAccess]
    public async Task<IActionResult> Edit(int id,
        [Bind("ProjectCode,ProjectName,Description,StartDate,EndDate,ManagerID,TeamLeadId,Division,Unit,Category,Team,Sponsor,Budget,ProjectStatus,TaskAssigneeLimit,Version")] Project input)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var project = await access.EditableProjects(User).SingleOrDefaultAsync(project => project.ProjectID == id);
        if (project == null)
            return NotFound();
        if (project.ProjectStatus == Project.CancelledStatus)
            return Conflict("This project was cancelled.");

        var account = await users.GetUserAsync(User);
        if (account == null)
            return Challenge();
        input.ProjectID = id;
        if (!ModelState.ContainsKey(nameof(Project.TaskAssigneeLimit)))
            input.TaskAssigneeLimit = project.TaskAssigneeLimit;
        input.Tasks = await db.Tasks.AsNoTracking().Where(task => task.ProjectId == id).ToListAsync();
        input.ProgressPercent = project.ProgressPercent;
        var charter = await db.ProjectCharters.AsNoTracking().SingleOrDefaultAsync(item => item.ProjectId == id);
        if (charter?.SponsorId == input.ManagerID)
            ModelState.AddModelError(nameof(Project.ManagerID), "Choose a project manager other than the assigned sponsor.");
        ViewData["CharterStatus"] = charter?.Status;
        if (charter is not null) input.Sponsor = project.Sponsor;
        if (charter is not null && charter.Status != ProjectCharter.Approved)
        {
            input.ProjectStatus = ProjectCharter.Draft;
            ModelState.Remove(nameof(Project.ProjectStatus));
        }
        else if (input.ProjectStatus == ProjectCharter.Draft)
            ModelState.AddModelError(nameof(Project.ProjectStatus), "Only a project awaiting charter approval can be Draft.");
        if (charter?.Status == ProjectCharter.Submitted)
            ModelState.AddModelError("", "The charter is under sponsor review. Project details can be edited after the decision.");
        if (input.ProjectStatus == "Completed" && !input.AllTasksCompleted)
            ModelState.AddModelError(nameof(Project.ProjectStatus), "Complete every project task before marking the project Completed.");
        if (charter?.Status == ProjectCharter.Approved && input.ProjectStatus == "Completed" && project.ProjectStatus != "Completed")
            ModelState.AddModelError(nameof(Project.ProjectStatus), "Submit closeout for sponsor approval to complete this project.");
        if (input.EndDate.Date != project.EndDate.Date && IsOverdueForExtension(project))
            ModelState.AddModelError(nameof(Project.EndDate), "Request an extension through Changes and Closeout to change the end date of an overdue project.");
        if (input.ProjectStatus == Project.DeferredStatus && project.ProjectStatus != Project.DeferredStatus)
            ModelState.AddModelError(nameof(Project.ProjectStatus), "Submit a deferral through Changes and Closeout for sponsor approval.");
        if (project.ProjectStatus == Project.DeferredStatus &&
            (input.ProjectStatus != Project.DeferredStatus || input.StartDate.Date != project.StartDate.Date || input.EndDate.Date != project.EndDate.Date))
            ModelState.AddModelError("", "Use Project Deferral to request sponsor approval before resuming or changing the schedule.");
        await ValidateProject(input, account, project);
        if (ModelState.IsValid)
        {
            input.CreatedBy = project.CreatedBy;
            input.CreatedDate = project.CreatedDate;
            input.LastRiskAssessmentAt = project.LastRiskAssessmentAt;
            db.Entry(project).Property(record => record.Version).OriginalValue = input.Version;
            input.Version = Guid.NewGuid();
            input.BoardPhaseMask = project.BoardPhaseMask;
            input.BoardPhaseNames = project.BoardPhaseNames;
            input.BoardPhaseLayout = project.BoardPhaseLayout;
            RecordProjectDates(project, input.StartDate, input.EndDate, account.Id, "Project schedule edited.");
            db.Entry(project).CurrentValues.SetValues(input);
            if (await SaveProject(project))
            {
                TempData["Notice"] = "Project changes saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
        }
        await LoadProjectOptions(account.Division, project.Division);
        return View(input);
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public IActionResult Delete(int id) =>
        Conflict("Project records are retained. Request cancellation through Changes and Closeout.");

    private IQueryable<User> ProjectAssignmentAccounts() => db.Users.Where(user => !user.IsDeactivated);

    private async Task LoadProjectOptions(string? assignedFormation, string? currentFormation = null)
    {
        var candidates = ProjectAssignmentAccounts();
        IEnumerable<string> formations = FormationDirectory.Names;
        if (!User.IsInRole(Role.Administrator) && !User.IsInRole(Role.CommandingOfficer))
        {
            var division = assignedFormation ?? (await users.GetUserAsync(User))?.Division;
            var allowedFormation = currentFormation ?? division;
            candidates = candidates.Where(user => user.Division != null && user.Division == allowedFormation);
            formations = string.IsNullOrWhiteSpace(allowedFormation) ? [] : [allowedFormation];
        }
        else if (!string.IsNullOrWhiteSpace(currentFormation) && !formations.Contains(currentFormation))
            formations = formations.Append(currentFormation);
        ViewData["Formations"] = new SelectList(formations);
        var accounts = await candidates.OrderBy(user => user.FullName ?? user.UserName).ThenBy(user => user.Id).ToListAsync();
        ViewData["ProjectAssignmentAccounts"] = new SelectList(accounts, nameof(Models.User.Id), nameof(Models.User.AssignmentLabel));
    }

    private async Task ValidateProject(Project input, User account, Project? current)
    {
        input.ProjectCode = input.ProjectCode?.Trim() ?? "";
        if (await db.Projects.AnyAsync(project => project.ProjectCode == input.ProjectCode && project.ProjectID != input.ProjectID))
            ModelState.AddModelError(nameof(Project.ProjectCode), "This project code already exists.");

        var restricted = !User.IsInRole(Role.Administrator) && !User.IsInRole(Role.CommandingOfficer);
        if (restricted && !string.Equals(input.Division, current?.Division ?? account.Division, StringComparison.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(Project.Division), "Use the assigned formation.");
        else if (!restricted && input.Division != current?.Division &&
            !FormationDirectory.Names.Contains(input.Division, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(Project.Division), "Choose a formation from the list.");

        if (restricted && !User.IsInRole(Role.Manager) && current != null && input.ManagerID != current.ManagerID)
            ModelState.AddModelError(nameof(Project.ManagerID), "Only a manager can change the project manager.");

        var candidates = ProjectAssignmentAccounts().Where(user => !restricted || user.Division == input.Division);
        if ((current is null || current.ManagerID != input.ManagerID) &&
            !await candidates.AnyAsync(user => user.Id == input.ManagerID))
            ModelState.AddModelError(nameof(Project.ManagerID), "Select an eligible project manager.");
        if (input.TeamLeadId is int leadId && current?.TeamLeadId != leadId &&
            !await candidates.AnyAsync(user => user.Id == leadId))
            ModelState.AddModelError(nameof(Project.TeamLeadId), "Select an eligible team lead.");
    }

    private async Task<bool> SaveProject(Project project)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException exception) when (exception is not DbUpdateConcurrencyException)
        {
            var codeExists = await db.Projects.AsNoTracking()
                .AnyAsync(other => other.ProjectCode == project.ProjectCode && other.ProjectID != project.ProjectID);
            if (!codeExists)
                throw;
            ModelState.AddModelError(nameof(Project.ProjectCode), "This project code already exists.");
            return false;
        }
    }
}
