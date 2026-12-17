using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public sealed class PhaseReview
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public LifecyclePhase Phase { get; set; }
    [MaxLength(4000)] public string Evidence { get; set; } = "";
    public string? EvidenceDetailsJson { get; set; }
    public List<PhaseEvidenceDocument> Documents { get; set; } = [];
    public byte[]? Picture { get; set; }
    [MaxLength(16)] public string? PictureType { get; set; }
    public string CompletedWork { get; set; } = "";
    [MaxLength(24)] public string Status { get; set; } = Submitted;
    public int SubmittedBy { get; set; }
    public DateTime SubmittedAt { get; set; }
    public int? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(1000)] public string? DecisionNote { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
}
