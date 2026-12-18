using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public enum RiskPriority { Low, Medium, High }
public enum RiskStatus { Open, Monitoring, Materialized, [Display(Name = "Resolved")] Closed }

public class ProjectRisk
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string Description { get; set; } = "";
    [MaxLength(2000)] public string? Impact { get; set; }
    [MaxLength(4000)] public string? ActionPlan { get; set; }
    [MaxLength(100)] public string Owner { get; set; } = "";
    public DateTime DueDate { get; set; }
    public DateTime ReportedAt { get; set; }
    public int Likelihood { get; set; }
    public int ImpactScore { get; set; }
    public int Score => Likelihood * ImpactScore;
    public RiskPriority Priority => PriorityFor(Score);
    public static RiskPriority PriorityFor(int score) =>
        score >= 15 ? RiskPriority.High : score >= 6 ? RiskPriority.Medium : RiskPriority.Low;
    public RiskStatus Status { get; set; }
    public int? LinkedIssueId { get; set; }
    public int? SourceTaskId { get; set; }
    public int? SourceMilestoneId { get; set; }
    public RiskKind? Kind { get; set; }
    [MaxLength(80)] public string? SourceModule { get; set; }
    public int? SourceRecordId { get; set; }
    [MaxLength(40)] public string? SignalKey { get; set; }
    public int? OwnerId { get; set; }
    public RiskDisposition Disposition { get; set; }
    public DateTime? SystemClosedAt { get; set; }
    public string Reference => $"R-{ReportedAt:yyyy}-{Id:D3}";
    public string DispositionLabel => Disposition switch
    {
        RiskDisposition.ClosureRequested => "Closure requested",
        RiskDisposition.UnderReview => "Under review",
        _ => Disposition.ToString()
    };
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
    public List<RiskUpdate> History { get; set; } = [];
    public bool IsOpen => Status is RiskStatus.Open or RiskStatus.Monitoring;
    public bool IsOverdue(DateTime today) => IsOpen && DueDate.Date < today;
    public string StatusLabel => Status == RiskStatus.Closed ? "Resolved" : Status.ToString();
}

public class RiskUpdate
{
    public int Id { get; set; }
    public int ProjectRiskId { get; set; }
    public DateTime PostedAt { get; set; }
    [MaxLength(256)] public string Author { get; set; } = "";
    [MaxLength(2300)] public string Note { get; set; } = "";
}

public record WeeklyRiskNote(int ProjectId, string ProjectName, DateTime UpdatedOn, string Risks);

public record RiskHistoryEntry(int RiskId, string Reference, string Title, string ProjectName,
    DateTime PostedAt, string Author, string Note);

public record RiskRegister(IReadOnlyList<ProjectRisk> Rows, IReadOnlyList<WeeklyRiskNote> WeeklyNotes,
    IReadOnlyList<RiskHistoryEntry> History, int Total, int High, int Medium, int Low, int Resolved, int Unresolved,
    int HistoryPage, int HistoryTotal, int RegisterPage, int RegisterTotal)
{
    public const int WeeklyPreviewSize = 5;
    public const int HistoryPageSize = 6;
    public const int RegisterPageSize = 8;
    public int HistoryPageCount => (int)Math.Ceiling((double)HistoryTotal / HistoryPageSize);
    public int RegisterPageCount => (int)Math.Ceiling((double)RegisterTotal / RegisterPageSize);
}
