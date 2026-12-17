using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class ProjectsController
{
    [HttpGet, SponsorAccess, Authorize(Roles = Role.ProjectSponsor)]
    public async Task<IActionResult> Charters()
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        return View(await access.SponsorCharters(accountId, ProjectCharter.Submitted).AsNoTracking().Include(item => item.Project)
            .OrderBy(item => item.SubmittedAt).ToListAsync());
    }

    [HttpGet]
    public async Task<IActionResult> Charter(int id)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var charter = await LoadCharter(id);
        if (charter is null || (charter.SponsorId != accountId &&
            !await access.For(User).AnyAsync(project => project.ProjectID == id)))
            return NotFound();
        return await ShowCharter(charter, accountId);
    }

    [HttpGet, SponsorAccess, Authorize(Roles = Role.ProjectSponsor)]
    public async Task<IActionResult> ReviewCharter(int id)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var charter = await LoadCharter(id);
        if (charter is null) return NotFound();
        if (!CanReviewCharter(charter, accountId)) return Forbid();
        return await ShowSponsorReview(charter);
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> ReturnCharterToDraft(int id, Guid version)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var charter = await LoadCharter(id);
        if (charter is null) return NotFound();
        if (charter.Status != ProjectCharter.Submitted || charter.SubmittedBy != accountId) return Forbid();
        if (charter.Version != version) return Conflict("The charter changed. Reopen it before continuing.");

        charter.Status = ProjectCharter.Draft;
        charter.SubmittedAt = null;
        charter.SubmittedBy = null;
        charter.Project.Version = Guid.NewGuid();
        return await PersistCharter(charter, "Charter returned to Draft. You can select a different sponsor and resubmit.");
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> SaveCharter(int id, Guid version, string? content, int? sponsorId, string operation, string? managerJustification)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var charter = await LoadCharter(id);
        if (charter is null) return NotFound();
        if (!CanDraftCharter(charter, accountId)) return Forbid();
        if (charter.Version != version) return Conflict("The charter changed. Reopen it before saving.");
        if (operation is not ("save" or "submit")) return BadRequest();
        content = content?.Trim();
        if (content?.Length > 4000)
            ModelState.AddModelError(nameof(content), "Keep the charter within 4,000 characters.");
        managerJustification = managerJustification?.Trim();
        if (managerJustification?.Length > 2000)
            ModelState.AddModelError(nameof(managerJustification), "Keep the manager justification within 2,000 characters.");
        if (operation == "submit" && string.IsNullOrEmpty(content))
            ModelState.AddModelError(nameof(content), "Enter the project charter before submitting it.");
        if ((operation == "submit" || sponsorId.HasValue) &&
            !await CharterSponsors(charter.Project, accountId).AnyAsync(user => user.Id == sponsorId))
            ModelState.AddModelError(nameof(sponsorId), "Choose a sponsor other than the project manager and submitter.");
        charter.Content = content;
        charter.ManagerJustification = managerJustification;
        charter.SponsorId = sponsorId;
        if (!ModelState.IsValid) return await ShowCharter(charter, accountId);

        if (operation == "submit")
        {
            charter.Status = ProjectCharter.Submitted;
            charter.SubmittedAt = DateTime.UtcNow;
            charter.SubmittedBy = accountId;
            charter.Project.Version = Guid.NewGuid();
        }
        return await PersistCharter(charter, operation == "submit" ? "Charter submitted for sponsor review." : "Charter draft saved.");
    }

    [HttpPost, SponsorAccess, Authorize(Roles = Role.ProjectSponsor)]
    public async Task<IActionResult> DecideCharter(int id, Guid version, string decision, string? decisionNote)
    {
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var charter = await LoadCharter(id);
        if (charter is null) return NotFound();
        if (!CanReviewCharter(charter, accountId)) return Forbid();
        if (charter.Version != version) return Conflict("The charter changed. Reopen it before deciding.");
        if (decision is not (ProjectCharter.Approved or ProjectCharter.Rejected)) return BadRequest();
        decisionNote = decisionNote?.Trim();
        if (decisionNote?.Length > 1000 || decision == ProjectCharter.Rejected && string.IsNullOrEmpty(decisionNote))
            ModelState.AddModelError(nameof(decisionNote), "Enter a rejection reason or an optional approval note up to 1,000 characters.");
        if (!ModelState.IsValid) return await ShowSponsorReview(charter);

        charter.Status = decision;
        charter.DecidedAt = DateTime.UtcNow;
        charter.DecisionNote = decisionNote;
        charter.Project.ProjectStatus = decision == ProjectCharter.Approved ? "Upcoming" : ProjectCharter.Draft;
        charter.Project.Version = Guid.NewGuid();
        if (decision == ProjectCharter.Approved)
            charter.Project.Sponsor = (await users.GetUserAsync(User))?.UserName;
        return await PersistCharter(charter, decision == ProjectCharter.Approved
            ? "Charter approved. The project moved to Upcoming." : "Charter rejected. The project remains in Draft.");
    }

    private Task<ProjectCharter?> LoadCharter(int id) => db.ProjectCharters.Include(item => item.Project)
        .SingleOrDefaultAsync(item => item.ProjectId == id);

    private IQueryable<User> CharterSponsors(Project project, int accountId)
    {
        return from user in db.Users
               where user.Id != accountId && user.Id != project.ManagerID &&
                     (user.Division == project.Division || user.Division == null) &&
                     (from membership in db.UserRoles
                      join role in db.Roles on membership.RoleId equals role.Id
                      where membership.UserId == user.Id && role.Name == Role.ProjectSponsor
                      select membership).Any()
               select user;
    }

    private bool CanDraftCharter(ProjectCharter charter, int accountId) =>
        Role.DepartmentManagers.Split(',').Any(User.IsInRole) &&
        (charter.Project.ManagerID == accountId || charter.Project.CreatedBy == accountId || User.IsInRole(Role.Administrator)) &&
        charter.Status is ProjectCharter.Draft or ProjectCharter.Rejected;

    private bool CanReviewCharter(ProjectCharter charter, int accountId) =>
        User.IsInRole(Role.ProjectSponsor) && charter.Status == ProjectCharter.Submitted && charter.SponsorId == accountId &&
        charter.SubmittedBy != accountId && charter.Project.ManagerID != accountId;

    private async Task<IActionResult> ShowSponsorReview(ProjectCharter charter)
    {
        ViewData["SponsorName"] = await db.Users.Where(user => user.Id == charter.SponsorId)
            .Select(user => user.FullName ?? user.UserName).SingleOrDefaultAsync();
        ViewData["ManagerName"] = await db.Users.Where(user => user.Id == charter.Project.ManagerID)
            .Select(user => user.FullName ?? user.UserName).SingleOrDefaultAsync();
        return View("SponsorReview", charter);
    }

    private async Task<IActionResult> ShowCharter(ProjectCharter charter, int accountId)
    {
        var canDraft = CanDraftCharter(charter, accountId);
        ViewData["CanDraft"] = canDraft;
        ViewData["CanRecall"] = charter.Status == ProjectCharter.Submitted && charter.SubmittedBy == accountId;
        if (canDraft)
            ViewData["Sponsors"] = await CharterSponsors(charter.Project, accountId).OrderBy(user => user.UserName)
                .Select(user => new SelectListItem(user.UserName ?? "Account", user.Id.ToString())).ToListAsync();
        ViewData["SponsorName"] = await db.Users.Where(user => user.Id == charter.SponsorId)
            .Select(user => user.UserName).SingleOrDefaultAsync();
        return View(nameof(Charter), charter);
    }

    private async Task<IActionResult> PersistCharter(ProjectCharter charter, string notice)
    {
        charter.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The project or charter changed. Reopen it before continuing."); }
        TempData["Notice"] = notice;
        return User.IsInRole(Role.ProjectSponsor)
            ? RedirectToAction(nameof(Charters))
            : RedirectToAction(nameof(Charter), new { id = charter.ProjectId });
    }
}
