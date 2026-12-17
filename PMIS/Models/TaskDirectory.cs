namespace PMIS.Models;

public record TaskDirectory(
    IReadOnlyList<ProjectTask> Tasks,
    IReadOnlyList<Project> Projects,
    IReadOnlyDictionary<int, string?> Assignees,
    string? Search,
    int? ProjectId,
    string? Status,
    int? AssigneeId,
    DateOnly? Due,
    int Page,
    int PageSize,
    int Total)
{
    public int PageCount => Math.Max(1, (int)Math.Ceiling((double)Total / PageSize));
}
