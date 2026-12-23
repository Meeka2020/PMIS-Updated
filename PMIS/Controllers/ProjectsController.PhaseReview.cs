using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using PMIS.Data;
using PMIS.Models;

namespace PMIS.Controllers;

public partial class ProjectsController
{
    [HttpGet, Authorize(Roles = Role.PmoOfficer)]
    public async Task<IActionResult> PhaseReviews() => View(await PmoReviews().AsNoTracking()
        .Where(review => review.Status == PhaseReview.Submitted)
        .OrderBy(review => review.SubmittedAt).ToListAsync());

    [HttpGet, Authorize(Roles = Role.ProjectAndReviewRoles)]
    public Task<IActionResult> ReviewPhase(int id, LifecyclePhase phase) => PhaseReviewPage(id, phase);

    private async Task<IActionResult> PhaseReviewPage(int id, LifecyclePhase phase, PhaseEvidenceForm? form = null)
    {
        if (!Enum.IsDefined(phase)) return NotFound();
        var reviewer = User.IsInRole(Role.PmoOfficer);
        var history = db.PhaseReviews.Where(review => review.ProjectId == id && review.Phase == phase);
        var accountId = CurrentPhaseAccountId();
        var accessible = access.For(User);
        if (User.IsInRole(Role.Staff))
            accessible = accessible.Where(project => project.ManagerID == accountId);
        var pmoHistory = PmoReviews();
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(project => project.ProjectID == id &&
            (accessible.Any(item => item.ProjectID == id) ||
             reviewer && pmoHistory.Any(review => review.ProjectId == id && review.Phase == phase)));
        if (project is null) return NotFound();

        var attempts = await history.AsNoTracking().OrderByDescending(review => review.Id).ToListAsync();
        var documents = await db.PhaseEvidenceDocuments.AsNoTracking()
            .Where(document => history.Any(review => review.Id == document.PhaseReviewId))
            .OrderBy(document => document.Id)
            .Select(document => new PhaseEvidenceDocumentLink(document.Id, document.PhaseReviewId, document.FileName))
            .ToListAsync();
        ViewData["Phase"] = phase;
        ViewData["Attempts"] = attempts;
        ViewData["Documents"] = documents.ToLookup(document => document.PhaseReviewId);
        var generated = new Dictionary<int, GeneratedPhaseEvidence>();
        var legacy = new Dictionary<int, PhaseEvidenceSnapshot>();
        foreach (var attempt in attempts.Where(review => review.EvidenceDetailsJson is not null))
        {
            using var details = JsonDocument.Parse(attempt.EvidenceDetailsJson!);
            if (details.RootElement.TryGetProperty(nameof(GeneratedPhaseEvidence.CapturedAt), out _))
                generated.Add(attempt.Id, details.RootElement.Deserialize<GeneratedPhaseEvidence>()!);
            else
                legacy.Add(attempt.Id, details.RootElement.Deserialize<PhaseEvidenceSnapshot>()!);
        }
        ViewData["GeneratedEvidence"] = generated;
        ViewData["EvidenceDetails"] = legacy;
        ViewData["EvidenceForm"] = form ?? new PhaseEvidenceForm();
        ViewData["ReviewerNames"] = await db.Users.Where(user => history.Any(review =>
            review.SubmittedBy == user.Id || review.DecidedBy == user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.UserName);
        var isAssignedManager = Role.DepartmentManagers.Split(',').Any(User.IsInRole) && project.ManagerID == accountId;
        if (attempts.Count == 0 || isAssignedManager && attempts[0].Status == PhaseReview.Rejected)
        {
            ViewData["EvidencePreview"] = await db.ReadPhaseEvidenceAsync(project, phase, DateTime.UtcNow);
            ViewData["EvidenceBlockReason"] = !isAssignedManager ? "Only the assigned Project Manager can submit phase evidence."
                : project.ProjectStatus == ProjectCharter.Draft ? "The project must leave Draft before you submit phase evidence."
                : await db.BlockReasonAsync(id, (int)phase, null);
        }
        ViewData["CanDecide"] = reviewer && attempts.FirstOrDefault() is { Status: PhaseReview.Submitted } pending &&
            await PmoReviews().AnyAsync(review => review.Id == pending.Id);
        if (ViewData["CanDecide"] is true && !generated.ContainsKey(attempts[0].Id))
            ViewData["CurrentReviewEvidence"] = await db.ReadPhaseEvidenceAsync(project, phase, DateTime.UtcNow);
        return View(nameof(ReviewPhase), project);
    }

    [HttpPost, Authorize(Roles = Role.DepartmentManagers)]
    public async Task<IActionResult> SubmitPhaseEvidence(int id, LifecyclePhase phase, PhaseEvidenceForm form)
    {
        if (!Enum.IsDefined(phase)) return NotFound();
        if (!ModelState.IsValid) return await PhaseReviewPage(id, phase, form);
        var accountId = CurrentPhaseAccountId();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var project = await access.For(User).AsNoTracking()
            .SingleOrDefaultAsync(item => item.ProjectID == id && item.ManagerID == accountId);
        if (project is null) return NotFound();
        if (project.ProjectStatus == ProjectCharter.Draft)
            return PhaseResult(id, phase, "The project must leave Draft before you submit phase evidence.");
        if (await db.BlockReasonAsync(id, (int)phase, null) is { } blocked)
            return PhaseResult(id, phase, blocked);
        if (await db.PhaseReviews.AnyAsync(review => review.ProjectId == id &&
            review.Phase == phase && review.Status != PhaseReview.Rejected))
            return PhaseResult(id, phase, "This phase already has a pending or approved review.");

        var snapshot = await db.ReadPhaseEvidenceAsync(project, phase, DateTime.UtcNow);
        if (!snapshot.MilestoneGateMet)
            return PhaseResult(id, phase, "Complete the phase milestones and their linked tasks before submitting evidence.");

        db.PhaseReviews.Add(new PhaseReview
        {
            ProjectId = id, Phase = phase, Evidence = form.ManagerComments?.Trim() ?? "",
            EvidenceDetailsJson = JsonSerializer.Serialize(snapshot), SubmittedBy = accountId,
            SubmittedAt = snapshot.CapturedAt
        });
        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 or 1205 })
        {
            return PhaseResult(id, phase, "This phase changed while you were submitting. Refresh the review page.");
        }
        return PhaseResult(id, phase, "Phase evidence submitted for PMO review.", success: true);
    }

    [HttpPost, Authorize(Roles = Role.PmoOfficer)]
    public async Task<IActionResult> DecidePhase(int id, Guid version, string? decision, string? note)
    {
        var review = await PmoReviews().SingleOrDefaultAsync(item => item.Id == id);
        if (review is null) return NotFound();
        if (review.Status != PhaseReview.Submitted || review.Version != version)
            return Conflict("This review changed. Reopen it to see the latest decision.");
        if (decision is not (PhaseReview.Approved or PhaseReview.Rejected)) return BadRequest();
        note = note?.Trim();
        if (string.IsNullOrEmpty(note) || note.Length > 1000)
            return PhaseResult(review.ProjectId, review.Phase, "Enter a decision reason using 1 to 1,000 characters.");

        review.Status = decision;
        review.DecisionNote = note;
        review.DecidedBy = CurrentPhaseAccountId();
        review.DecidedAt = DateTime.UtcNow;
        review.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("This review already changed. Reopen it."); }
        return PhaseResult(review.ProjectId, review.Phase, decision == PhaseReview.Approved
            ? "Phase approved. The project manager can continue to the next phase."
            : "Decision recorded. Phase placed in Backlog pending rework.", success: true);
    }

    private IQueryable<PhaseReview> PmoReviews()
    {
        var accountId = CurrentPhaseAccountId();
        return db.PhaseReviews.Include(review => review.Project)
            .Where(review => review.SubmittedBy != accountId && review.Project.ManagerID != accountId &&
                db.Users.Any(user => user.Id == accountId && user.Division != null &&
                    user.Division == review.Project.Division));
    }

    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> PhaseEvidencePicture(int id)
    {
        var result = await AccessiblePhaseEvidence().Where(review => review.Id == id)
            .Select(review => new { review.Picture, review.PictureType }).SingleOrDefaultAsync();
        if (result?.Picture is null || result.PictureType is not ("image/png" or "image/jpeg"))
            return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(result.Picture, result.PictureType);
    }

    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DownloadPhaseEvidence(int id)
    {
        var reviews = AccessiblePhaseEvidence();
        var document = await db.PhaseEvidenceDocuments.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == id && reviews.Any(review => review.Id == item.PhaseReviewId));
        if (document is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(document.Content, document.ContentType, document.FileName);
    }

    private IQueryable<PhaseReview> AccessiblePhaseEvidence()
    {
        var accountId = CurrentPhaseAccountId();
        var accessible = access.For(User);
        if (User.IsInRole(Role.Staff))
            accessible = accessible.Where(project => project.ManagerID == accountId);
        var reviewer = User.IsInRole(Role.PmoOfficer);
        var scopedReviews = PmoReviews();
        return db.PhaseReviews.AsNoTracking().Where(review =>
            accessible.Any(project => project.ProjectID == review.ProjectId) ||
            reviewer && scopedReviews.Any(item => item.Id == review.Id));
    }

    private int CurrentPhaseAccountId() => int.TryParse(users.GetUserId(User), out var id) ? id : 0;

    private IActionResult PhaseResult(int id, LifecyclePhase phase, string message, bool success = false)
    {
        TempData[success ? "Notice" : "Error"] = message;
        return RedirectToAction(nameof(ReviewPhase), new { id, phase });
    }
}
