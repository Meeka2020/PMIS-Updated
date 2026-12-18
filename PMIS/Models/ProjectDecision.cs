using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public enum ProjectDecisionKind
{
    [Display(Name = "Change request")] Change,
    [Display(Name = "Closeout")] Closeout,
    [Display(Name = "Schedule extension")] Extension,
    [Display(Name = "Project deferral")] Deferral,
    [Display(Name = "Project cancellation")] Cancellation,
    TaskDeferral,
    MilestoneDeferral,
    Resumption
}

public class ProjectDecision
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public ProjectDecisionKind Kind { get; set; }
    [MaxLength(4000)] public string Evidence { get; set; } = "";
    [MaxLength(24)] public string Status { get; set; } = Submitted;
    public int SubmittedById { get; set; }
    public DateTime SubmittedAt { get; set; }
    public DateOnly? PreviousEndDate { get; set; }
    public DateOnly? ProposedEndDate { get; set; }
    public int TargetId { get; set; }
    public int? RevisesDeferralId { get; set; }
    [MaxLength(200)] public string? TargetName { get; set; }
    public bool ManagerReview { get; set; }
    public Guid? TargetVersion { get; set; }
    public DateOnly? PreviousStartDate { get; set; }
    public DateOnly? ProposedResumeDate { get; set; }
    public DateOnly? ReviewDate { get; set; }
    [MaxLength(1000)] public string? ScheduleImpact { get; set; }
    [MaxLength(32)] public string? PreviousStatus { get; set; }
    public bool WasOverdue { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public int? ResolvedById { get; set; }
    [MaxLength(24)] public string? Resolution { get; set; }
    [MaxLength(1000)] public string? ResolutionReason { get; set; }
    public int? ExtensionSponsorId { get; set; }
    public int? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(1000)] public string? DecisionReason { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
    public bool IsDeferral => Kind is ProjectDecisionKind.Deferral or ProjectDecisionKind.TaskDeferral or ProjectDecisionKind.MilestoneDeferral;
    public string DecisionStatusLabel => Status == Submitted
        ? (ManagerReview ? "Awaiting Project Manager" : "Awaiting Sponsor")
        : Resolution ?? (IsDeferral && Status == Approved ? Project.DeferredStatus : Status);
    public string KindLabel => Kind switch
    {
        ProjectDecisionKind.Change => "Change request",
        ProjectDecisionKind.Extension => "Schedule extension",
        ProjectDecisionKind.Deferral => "Project deferral",
        ProjectDecisionKind.TaskDeferral => "Task deferral",
        ProjectDecisionKind.MilestoneDeferral => "Milestone deferral",
        ProjectDecisionKind.Cancellation => "Project cancellation",
        ProjectDecisionKind.Resumption => "Project resumption",
        _ => "Closeout"
    };
}

public record DeferralPage(Project Project, ProjectDecisionKind Kind, int TargetId, string TargetName,
    string CurrentStatus, DateOnly OriginalDate, string ScheduleContext, bool CanSubmit, bool CanResolve,
    IReadOnlyList<ProjectDecision> History);

public record ProjectDecisionPage(Project Project, IReadOnlyList<ProjectDecision> Requests,
    bool CanSubmit, bool CanDecide, int OpenIssues, int ActiveRisks,
    bool CanRequestExtension = false, IReadOnlyList<ProjectDateChange>? DateHistory = null);
