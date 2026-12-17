namespace PMIS.Models;

public static class Role
{
    public const string Staff = "Staff";
    public const string ProjectSponsor = "Project Sponsor";
    public const string PmoOfficer = "PMO Officer";
    public const string Manager = "Manager";
    public const string SystemAdministrator = "System Administrator";
    public const string CommandingOfficer = "Commanding Officer";
    public const string Administrator = "Administrator";
    public const string ExecutiveSponsor = "Executive Sponsor / Steering Committee";
    public const string PortfolioSponsor = "Portfolio Sponsor";
    public const string AssistantProjectManager = "Assistant Project Manager / Project Coordinator";
    public const string TeamLead = "Team Lead";
    public const string EndUser = "End User";
    public const string PmoManager = "PMO Manager";
    public const string ProjectRoles = Staff + "," + TeamLead + "," + Manager + "," + CommandingOfficer + "," + Administrator;
    public const string ProjectAndReviewRoles = ProjectRoles + "," + PmoOfficer + "," + ProjectSponsor;
    public const string DepartmentManagers = Manager + "," + CommandingOfficer + "," + Administrator;
    public const string PortfolioReportRoles = DepartmentManagers + "," + PmoOfficer;
    public const string ResourceRoles = DepartmentManagers;
    public const string AccountManagers = SystemAdministrator + "," + CommandingOfficer + "," + Administrator;
    public const string AccountAdministrators = SystemAdministrator + "," + Administrator;
    public const string InventoryManagers = CommandingOfficer + "," + Administrator;

    public static bool IsTaskContributor(System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole(Staff) || user.IsInRole(TeamLead);
    public static IReadOnlyList<string> All { get; } =
        [ExecutiveSponsor, PortfolioSponsor, ProjectSponsor, Manager, AssistantProjectManager, TeamLead,
         Staff, EndUser, PmoOfficer, PmoManager, SystemAdministrator, CommandingOfficer, Administrator];

    public static string DisplayName(string role) => role switch
    {
        Manager => "Project Manager",
        Staff => "Project Team Member",
        PmoOfficer => "PMO Officer — Governance, Compliance & Reporting",
        PmoManager => "PMO Manager — Head of PMO / Portfolio Governance",
        _ => role
    };
}
