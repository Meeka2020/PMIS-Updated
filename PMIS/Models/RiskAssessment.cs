using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public enum RiskKind
{
    Schedule = 1, MilestoneDelay, Resource, Operational, Budget, Quality,
    [Display(Name = "External dependency")] Dependency,
    Technical, Procurement, Stakeholder, Security, Regulatory
}
public enum RiskDisposition { UnderReview, Accepted, Escalated, ClosureRequested }

public class ProjectRiskInputs
{
    public int ProjectId { get; set; }
    [Range(typeof(decimal), "0", "9999999999999999.99"), Display(Name = "Actual cost (J$)")]
    public decimal? ActualCost { get; set; }
    [Range(typeof(decimal), "0", "99999999.99"), Display(Name = "Allocated hours")]
    public decimal? AllocatedHours { get; set; }
    [Range(typeof(decimal), "0", "99999999.99"), Display(Name = "Available hours")]
    public decimal? AvailableHours { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
}

public class ProjectDependency
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    [Required, MaxLength(180), Display(Name = "External deliverable")]
    public string Title { get; set; } = "";
    [Required, Display(Name = "Planned delivery")]
    public DateOnly? PlannedDelivery { get; set; }
    public bool Delivered { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
}

public class RiskReviewForm
{
    [Display(Name = "Risk owner")] public int? OwnerId { get; set; }
    [StringLength(4000), Display(Name = "Mitigation action")] public string? ActionPlan { get; set; }
    [StringLength(2000), Display(Name = "Review comment")] public string? Comment { get; set; }
    [EnumDataType(typeof(RiskDisposition))] public RiskDisposition Disposition { get; set; }
    [EnumDataType(typeof(RiskStatus))] public RiskStatus? Status { get; set; }
    [Display(Name = "Related issue")] public int? LinkedIssueId { get; set; }
    public Guid Version { get; set; }
}

public class RiskEntryForm
{
    public static IReadOnlyList<RiskKind> Categories { get; } =
        [RiskKind.Technical, RiskKind.Schedule, RiskKind.Budget, RiskKind.Resource, RiskKind.Procurement,
         RiskKind.Operational, RiskKind.Stakeholder, RiskKind.Security, RiskKind.Regulatory, RiskKind.Dependency];

    [Required, StringLength(200), Display(Name = "Risk name")] public string Title { get; set; } = "";
    [Required, StringLength(4000), Display(Name = "Cause and potential impact")] public string Description { get; set; } = "";
    [Display(Name = "Related task")] public int? TaskId { get; set; }
    [Display(Name = "Related milestone")] public int? MilestoneId { get; set; }
    [Required, Display(Name = "Risk category")] public RiskKind? Kind { get; set; }
    [Display(Name = "Risk owner")] public int? OwnerId { get; set; }
    [StringLength(4000), Display(Name = "Planned response")] public string? ActionPlan { get; set; }
    [Required, Range(1, 5)] public int? Likelihood { get; set; }
    [Required, Range(1, 5), Display(Name = "Impact")] public int? ImpactScore { get; set; }
    [Required, Display(Name = "Review due date")] public DateOnly? DueDate { get; set; }
}
