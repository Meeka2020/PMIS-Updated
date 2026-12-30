namespace PMIS.Models;

public record DashboardViewModel(
    DateTime AsOfDate,
    IReadOnlyList<PortfolioProject> Projects,
    int AssignedTasks,
    int CompletedTasks,
    int OnHoldTasks,
    IReadOnlyList<PortfolioMilestone> UpcomingMilestones,
    int MilestonesDueSoon,
    int OpenIssueCount,
    IReadOnlyList<DashboardIssue> OpenIssues,
    IReadOnlyList<ProjectRisk> RecentRisks,
    IReadOnlyList<DashboardDecisionAlert> DecisionAlerts,
    int ResolvedRiskCount, int UnresolvedRiskCount);

public record DashboardIssue(int Id, string ProjectName, string Title, IssueSeverity Severity, IssueStatus Status, DateTime DueDate);
public record DashboardDecisionAlert(int ProjectId, string ProjectName, string Heading, string? Reason, string Action,
    string? Fragment = null, int? TaskId = null, int? MilestoneId = null, int? DeferralId = null, int? RequestId = null);
