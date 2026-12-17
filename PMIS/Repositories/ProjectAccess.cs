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
                project.Tasks.Any(task => task.AssigneeId == id || task.AdditionalAssignees.Any(item => item.UserId == id)));

        return db.Projects.Where(project => false);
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
        return db.ProjectDecisions.Where(request => request.SubmittedById != accountId &&
            (approved.Any(charter => charter.ProjectId == request.ProjectId) ||
                (request.Kind == ProjectDecisionKind.Extension && request.ExtensionSponsorId == accountId &&
                    request.Project.ManagerID != accountId &&
                    !db.ProjectCharters.Any(charter => charter.ProjectId == request.ProjectId))));
    }
}
