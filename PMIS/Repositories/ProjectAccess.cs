using System.Security.Claims;
using PMIS.Data;
using PMIS.Models;

namespace PMIS.Repositories;

public class ProjectAccess(PMISDbContext db)
{
    public IQueryable<Project> For(ClaimsPrincipal user)
    {
        if (user.IsInRole(Role.CommandingOfficer) || user.IsInRole(Role.Administrator))
            return db.Projects;

        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return db.Projects.Where(project => false);

        if (user.IsInRole(Role.Manager))
            return InFormation(id);

        if (Role.IsTaskContributor(user))
            return db.Projects.Where(project => project.CreatedBy == id ||
                project.Milestones.Any(milestone => milestone.OwnerId == id) ||
                project.Tasks.Any(task => task.AssigneeId == id || task.AdditionalAssignees.Any(item => item.UserId == id)));

        return db.Projects.Where(project => false);
    }

    public IQueryable<Project> ReportingProjects(ClaimsPrincipal user)
    {
        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return db.Projects.Where(project => false);

        return For(user).Where(project =>
            (project.ProjectStatus == "Upcoming" || project.ProjectStatus == "Active" || project.ProjectStatus == "Delayed") &&
            (project.ManagerID == id || project.Milestones.Any(milestone => milestone.OwnerId == id) ||
                project.Tasks.Any(task => task.Status != ProjectTask.CancelledStatus &&
                    (task.AssigneeId == id || task.AdditionalAssignees.Any(item => item.UserId == id)))));
    }

    public IQueryable<ProjectTask> ReportingTasks(int projectId, int accountId) =>
        db.Tasks.Where(task => task.ProjectId == projectId && task.Status != ProjectTask.CancelledStatus &&
            (task.Project!.ManagerID == accountId || task.AssigneeId == accountId ||
                task.AdditionalAssignees.Any(item => item.UserId == accountId)));

    public IQueryable<ProjectMilestone> ReportingMilestones(int projectId, int accountId)
    {
        var tasks = ReportingTasks(projectId, accountId);
        return db.Milestones.Where(milestone => milestone.ProjectId == projectId &&
            (milestone.Project!.ManagerID == accountId || milestone.OwnerId == accountId ||
                tasks.Any(task => task.MilestoneId == milestone.Id)));
    }

    public IQueryable<Project> InFormation(int accountId) =>
        db.Projects.Where(project => db.Users.Any(account =>
            account.Id == accountId && account.Division != null && account.Division != "" &&
            account.Division == project.Division));

    public IQueryable<ProjectCharter> SponsorCharters(int accountId, string status) =>
        db.ProjectCharters.Where(charter => charter.SponsorId == accountId && charter.Status == status &&
            charter.Project.ManagerID != accountId && (charter.SubmittedBy == null || charter.SubmittedBy != accountId));

    public IQueryable<ProjectDecision> SponsorDecisions(int accountId)
    {
        var approved = SponsorCharters(accountId, ProjectCharter.Approved);
        return db.ProjectDecisions.Where(request => !request.ManagerReview && request.SubmittedById != accountId &&
            (approved.Any(charter => charter.ProjectId == request.ProjectId) ||
                (request.Kind == ProjectDecisionKind.Extension && request.ExtensionSponsorId == accountId &&
                    request.Project.ManagerID != accountId &&
                    !db.ProjectCharters.Any(charter => charter.ProjectId == request.ProjectId))));
    }

    public IQueryable<ProjectDecision> PendingDeferrals(IQueryable<Project> projects) =>
        db.ProjectDecisions.Where(request => request.Status == ProjectDecision.Submitted &&
            (request.Kind == ProjectDecisionKind.Deferral || request.Kind == ProjectDecisionKind.TaskDeferral ||
             request.Kind == ProjectDecisionKind.MilestoneDeferral) &&
            projects.Any(project => project.ProjectID == request.ProjectId && project.ProjectStatus != Project.CancelledStatus));
}
