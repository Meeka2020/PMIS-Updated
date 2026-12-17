using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public sealed class PhaseEvidenceForm
{
    [StringLength(4000), Display(Name = "Manager comments")]
    public string? ManagerComments { get; set; }
}

public sealed class PhaseEvidenceDocument
{
    public int Id { get; set; }
    public int PhaseReviewId { get; set; }
    [MaxLength(180)] public string FileName { get; set; } = "";
    [MaxLength(32)] public string ContentType { get; set; } = "";
    public byte[] Content { get; set; } = [];
}

public record PhaseEvidenceDocumentLink(int Id, int PhaseReviewId, string FileName);
public record PhaseEvidenceDeliverable(string Task, string Evidence, DateTime SubmittedAt);
public record PhaseEvidenceRegisterItem(string Reference, string Title, string Severity, string Status);

public record PhaseEvidenceSnapshot(string Readiness, string? DeliverableReferences, string Stakeholder,
    DateOnly SignOffDate, string SignOffReference, string RiskIssueUpdate,
    IReadOnlyList<PhaseEvidenceDeliverable> Deliverables, IReadOnlyList<PhaseEvidenceRegisterItem> Risks,
    IReadOnlyList<PhaseEvidenceRegisterItem> Issues);

public record PhaseEvidenceMilestone(string Title, DateOnly TargetDate, string Status, int CompletedTasks, int LinkedTasks);
public record PhaseEvidenceTask(string Reference, string Subject, string Status);
public record PhaseEvidenceResource(string Name, int Quantity, ResourceRequestStatus Status, ResourceAllocationType AllocationType);
public record PhaseEvidenceUpdate(DateTime UpdatedOn, string Highlights, string? Risks, string? Issues, string? NextSteps);
public record PhaseEvidenceRequirement(string Label, string Result, bool Complete);
public record PhaseEvidenceProjectWork(int CompletedMilestones, int Milestones, int CompletedTasks, int Tasks,
    int UnassignedTasks, int CompletedUnassignedTasks);

public record GeneratedPhaseEvidence(DateTime CapturedAt, string Summary, string WorkScope, bool MilestoneGateMet,
    IReadOnlyList<PhaseEvidenceMilestone> Milestones, IReadOnlyList<PhaseEvidenceTask> Tasks,
    IReadOnlyList<PhaseEvidenceResource> Resources, decimal? AllocatedHours, decimal? AvailableHours, decimal PlannedBudget,
    decimal? ActualCost, DateTime? LastRiskAssessmentAt, IReadOnlyList<PhaseEvidenceRegisterItem> Risks,
    IReadOnlyList<PhaseEvidenceRegisterItem> Issues, PhaseEvidenceUpdate? LatestUpdate,
    IReadOnlyList<PhaseEvidenceRequirement> Requirements, PhaseEvidenceProjectWork? ProjectWork = null);
