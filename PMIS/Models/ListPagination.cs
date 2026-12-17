namespace PMIS.Models;

public record ListPagination(int RequestedPage, int Total, int PageSize, string Action,
    string ItemLabel, Dictionary<string, string?> Filters, string PageKey = "page", string? Fragment = null)
{
    public int PageCount => Math.Max(1, (int)Math.Ceiling((double)Total / PageSize));
    public int Page => Math.Clamp(RequestedPage, 1, PageCount);
    public int Offset => (Page - 1) * PageSize;

    public Dictionary<string, string?> Route(int page) => new(Filters)
    {
        [PageKey] = page.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };
}
