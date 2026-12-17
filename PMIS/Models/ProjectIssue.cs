using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public enum IssueSeverity { Low, Medium, High, Critical }
public enum IssueStatus { Open, InProgress, Resolved, Closed }

public class IssueForm
{
    [Display(Name = "Related task")] public int? TaskId { get; set; }
    [Display(Name = "Related milestone")] public int? MilestoneId { get; set; }
    [Range(1, int.MaxValue), Display(Name = "Project")]
    public int ProjectId { get; set; }

    [Required, StringLength(200)]
    public string Title { get; set; } = "";

    [Required, StringLength(4000)]
    public string Description { get; set; } = "";

    [StringLength(2000), Display(Name = "Impact on tasks or milestones")]
    public string? Impact { get; set; }

    [StringLength(4000), Display(Name = "Action plan")]
    public string? ActionPlan { get; set; }

    [Required, DataType(DataType.Date), Display(Name = "Resolution due date")]
    [Microsoft.AspNetCore.Mvc.ModelBinder(BinderType = typeof(ProjectDateBinder))]
    public DateTime? DueDate { get; set; }

    [EnumDataType(typeof(IssueSeverity))]
    public IssueSeverity Severity { get; set; }

    [EnumDataType(typeof(IssueStatus))]
    public IssueStatus Status { get; set; }

    [StringLength(2000), Display(Name = "Update note")]
    public string? Note { get; set; }

    [Display(Name = "Related weekly risk update")]
    public int? RiskUpdateId { get; set; }
    public Guid Version { get; set; }
}

public class ProjectIssue
{
    public int Id { get; set; }
    public int? ReportedById { get; set; }
    public int? SourceTaskId { get; set; }
    public int? SourceMilestoneId { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string Description { get; set; } = "";
    [MaxLength(2000)] public string? Impact { get; set; }
    [MaxLength(4000)] public string? ActionPlan { get; set; }
    [MaxLength(100)] public string Owner { get; set; } = "";
    public DateTime DueDate { get; set; }
    public DateTime ReportedAt { get; set; }
    public IssueSeverity Severity { get; set; }
    public IssueStatus Status { get; set; }
    public int? RiskUpdateId { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int? DeletedById { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
    public List<IssueUpdate> History { get; set; } = [];
    public bool IsOpen => Status is IssueStatus.Open or IssueStatus.InProgress;
    public bool IsOverdue(DateTime today) => IsOpen && DueDate.Date < today;
    public string StatusLabel => Status == IssueStatus.InProgress ? "In progress" : Status.ToString();
}

public class IssueUpdate
{
    public int Id { get; set; }
    public int ProjectIssueId { get; set; }
    public DateTime PostedAt { get; set; }
    [MaxLength(256)] public string Author { get; set; } = "";
    [MaxLength(2300)] public string Note { get; set; } = "";
}

public record WeeklyIssueNote(int UpdateId, int ProjectId, string ProjectName, DateTime UpdatedOn, string Issues, int? SubmittedById);

public record IssueRegister(IReadOnlyList<ProjectIssue> Rows, IReadOnlyList<WeeklyIssueNote> WeeklyNotes,
    int Open, int Critical, int Overdue, int Resolved, int HistoryPage, int HistoryTotal)
{
    public const int PreviewSize = 5;
    public const int HistoryPageSize = 6;
    public int HistoryPageCount => (int)Math.Ceiling((double)HistoryTotal / HistoryPageSize);
}
