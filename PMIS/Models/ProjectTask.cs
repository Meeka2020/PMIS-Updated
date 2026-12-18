using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PMIS.Models;

public class ProjectTask : IValidatableObject
{
    [StringLength(16)]
    public string Priority { get; set; } = "Normal";
    public bool ShowChecklistOnBoard { get; set; }
    public List<TaskChecklistItem> Checklist { get; set; } = [];
    public List<TaskComment> Comments { get; set; } = [];
    public static IReadOnlyList<string> Priorities { get; } = ["Low", "Normal", "High", "Urgent"];
    [ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();
    public DateTime? DeletedAt { get; set; }
    public int? DeletedById { get; set; }

    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project? Project { get; set; }
    public int? BoardPhase { get; set; }

    [Display(Name = "Milestone")]
    public int? MilestoneId { get; set; }

    [Required, StringLength(200)]
    public string Subject { get; set; } = "";

    [Range(1, int.MaxValue), Display(Name = "Assigned to")]
    public int? AssigneeId { get; set; }
    public List<ProjectTaskAssignee> AdditionalAssignees { get; set; } = [];
    [NotMapped]
    public IEnumerable<int> AssignedUserIds => AssigneeId is int primary
        ? AdditionalAssignees.Select(item => item.UserId).Prepend(primary)
        : AdditionalAssignees.Select(item => item.UserId);

    [Required, StringLength(32)]
    public string Status { get; set; } = "Not Started";

    [DataType(DataType.Date), Display(Name = "Start date")]
    [Microsoft.AspNetCore.Mvc.ModelBinder(BinderType = typeof(ProjectDateBinder))]
    public DateTime StartDate { get; set; }

    [DataType(DataType.Date), Display(Name = "End date")]
    [Microsoft.AspNetCore.Mvc.ModelBinder(BinderType = typeof(ProjectDateBinder))]
    public DateTime EndDate { get; set; }

    [StringLength(4000), Display(Name = "Task updates")]
    public string? Notes { get; set; }

    public const string CompletedStatus = "Completed";
    public const string OnHoldStatus = "On Hold";
    public const string CancelledStatus = "Cancelled";
    public const string DeferredStatus = "Deferred";

    public static string? NormalizeStatus(string? status) =>
        string.Equals(status, "Blocked", StringComparison.OrdinalIgnoreCase) ? OnHoldStatus : status;

    public static IReadOnlyList<string> Statuses { get; } =
        ["Not Started", "In Progress", OnHoldStatus, CompletedStatus];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate == default || EndDate == default || EndDate.Date < StartDate.Date)
            yield return new ValidationResult("Provide a start date and an end date on or after it.", [nameof(EndDate)]);

        if (!Statuses.Contains(Status))
            yield return new ValidationResult("Select a valid task status.", [nameof(Status)]);
    }
}

public class TaskChecklistItem
{
    public int Id { get; set; }
    public int TaskId { get; set; }
    [MaxLength(200)]
    public string Text { get; set; } = "";
    public bool Completed { get; set; }
    public int Position { get; set; }
}

public class TaskComment
{
    public bool IsDeliverable { get; set; }
    public bool IsPrivateUpdate { get; set; }
    public int Id { get; set; }
    public int TaskId { get; set; }
    public int AuthorId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int? DeletedById { get; set; }
    [MaxLength(2000)]
    public string Text { get; set; } = "";
}

public class ProjectTaskAssignee
{
    public int TaskId { get; set; }
    public int UserId { get; set; }
}

public class TaskWorkUpdate
{
    public int Id { get; set; }
    public int TaskId { get; set; }
    public int AuthorId { get; set; }
    public DateTime CreatedAt { get; set; }
    [MaxLength(500)] public string? Changes { get; set; }
    [MaxLength(4000)] public string? Note { get; set; }
    [MaxLength(80)] public string? AuthorRole { get; set; }
    public TaskNoteAudience? NoteAudience { get; set; }
    public Guid? SubmissionKey { get; set; }
}

public enum TaskNoteAudience { ProjectManager = 1, ProjectTeam = 2 }
