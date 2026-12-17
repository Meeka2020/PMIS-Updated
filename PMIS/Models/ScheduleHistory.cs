using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class ProjectDateChange
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public DateOnly PreviousStartDate { get; set; }
    public DateOnly PreviousEndDate { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public DateTime ChangedAt { get; set; }
    public int ChangedById { get; set; }
    [MaxLength(1000)] public string Reason { get; set; } = "";
}

public class MilestoneDateRequest
{
    public int Id { get; set; }
    public int MilestoneId { get; set; }
    public int RequestedById { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateOnly PreviousDate { get; set; }
    public DateOnly ProposedDate { get; set; }
    [MaxLength(1000)] public string Reason { get; set; } = "";
    [MaxLength(24)] public string Status { get; set; } = ProjectDecision.Submitted;
    public int? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(1000)] public string? DecisionReason { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
}
