namespace PMIS.Models;

public record ProjectIndexViewModel(
    IReadOnlyList<PortfolioProject> Projects,
    IReadOnlyList<string> Divisions,
    IReadOnlyDictionary<string, int> StatusCounts,
    string Search,
    string? Division,
    string? Status,
    int Page,
    int PageSize,
    int Total)
{
    public int PageCount => Math.Max(1, (int)Math.Ceiling((double)Total / PageSize));
}
