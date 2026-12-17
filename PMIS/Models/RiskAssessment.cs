using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public enum RiskKind { Schedule = 1, MilestoneDelay, Resource, Operational, Budget, Quality, Dependency }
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
    public Guid Version { get; set; }
}
