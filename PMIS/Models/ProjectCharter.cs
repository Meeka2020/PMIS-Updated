using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class ProjectCharter
{
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public int? SponsorId { get; set; }
    [MaxLength(4000)]
    public string? Content { get; set; }
    [MaxLength(2000)]
    public string? ManagerJustification { get; set; }
    [MaxLength(24)]
    public string Status { get; set; } = Draft;
    public int? SubmittedBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(1000)]
    public string? DecisionNote { get; set; }
    [ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();

    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

public class CharterDecision
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public int SponsorId { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime DecidedAt { get; set; }
    [MaxLength(24)] public string Status { get; set; } = "";
    [MaxLength(1000)] public string? DecisionNote { get; set; }
}
