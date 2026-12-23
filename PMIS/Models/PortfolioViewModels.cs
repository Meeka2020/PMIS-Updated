namespace PMIS.Models;

using System.Linq.Expressions;

public record PortfolioProject(Project Project, int TaskCount, int CompletedTasks, int OnHoldTasks,
    string? Risks, string? Issues, DateTime? UpdatedOn)
{
    public decimal TaskProgress => PMIS.Models.Project.CalculateTaskProgress(CompletedTasks, TaskCount);
    public string? ScheduleStatus { get; init; }
}

public record PortfolioTask(int Id, int ProjectId, string ProjectName, string Subject, string Status,
    DateTime EndDate, string? Assignee);

public record ReportingTaskDetails(int Id, string Subject, string Status, DateTime StartDate, DateTime EndDate);

public record PortfolioMilestone(int ProjectId, string ProjectName, string Title, DateTime TargetDate,
    string Status, int MilestoneId, string Owner, int CompletedTasks, int TaskCount)
{
    public decimal? Progress => ProjectMilestone.CalculateProgress(CompletedTasks, TaskCount);

    public bool IsUpcoming(DateTime today) => Status is not ("Completed" or "Deferred" or "Cancelled") && TargetDate.Date >= today.Date;
    public bool IsDueSoon(DateTime today) => IsUpcoming(today) && TargetDate.Date < today.Date.AddDays(7);
}

public static class PortfolioDisplay
{
    public static Expression<Func<Project, string>> ScheduleStatusOn(DateTime today) =>
        project => (project.ProjectStatus == "Active" || project.ProjectStatus == "Upcoming") &&
            project.EndDate < today ? "Delayed" : project.ProjectStatus;

    public static string Health(string status) => status switch
    {
        "Active" => "On track",
        "Delayed" => "Off track",
        _ => status
    };

    public static string BoardColumn(string status) => status switch
    {
        "Completed" => "Done",
        _ => status
    };
}
