namespace PMIS.Models;

public record SponsorReportEntry(string ProjectCode, string ProjectName, string Category, string Outcome,
    DateTime DecidedAt, string? Reason)
{
    public string OutcomeLabel => (Category, Outcome) switch
    {
        ("Closeout", ProjectDecision.Rejected) => "Returned for rework",
        (_, ProjectDecision.Cancelled) => "Cancellation confirmed",
        _ => Outcome
    };
}

public record SponsorReportTotals(string Category, int Approved, int Rejected, int Cancelled)
{
    public int Total => Approved + Rejected + Cancelled;
}

public record SponsorDecisionReport(DateOnly From, DateOnly To, string SponsorName,
    IReadOnlyList<SponsorReportEntry> Entries, IReadOnlyList<SponsorReportTotals> Totals, int ResumptionRequests)
{
    public int CharterProjects(string outcome) =>
        Entries.Where(item => item.Category == "Charter review" && item.Outcome == outcome)
            .Select(item => item.ProjectCode).Distinct().Count();
}
