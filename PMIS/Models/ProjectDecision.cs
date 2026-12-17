using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public enum ProjectDecisionKind
{
    [Display(Name = "Change request")] Change,
    [Display(Name = "Closeout")] Closeout,
    [Display(Name = "Schedule extension")] Extension,
    [Display(Name = "Project deferral")] Deferral,
    [Display(Name = "Project cancellation")] Cancellation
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
    public int? ExtensionSponsorId { get; set; }
    public int? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(1000)] public string? DecisionReason { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
    public string KindLabel => Kind switch
    {
        ProjectDecisionKind.Change => "Change request",
        ProjectDecisionKind.Extension => "Schedule extension",
        ProjectDecisionKind.Deferral => "Project deferral",
        ProjectDecisionKind.Cancellation => "Project cancellation",
        _ => "Closeout"
    };
}

public record ProjectDecisionPage(Project Project, IReadOnlyList<ProjectDecision> Requests,
    bool CanSubmit, bool CanDecide, int OpenIssues, int ActiveRisks,
    bool CanRequestExtension = false, IReadOnlyList<ProjectDateChange>? DateHistory = null);
