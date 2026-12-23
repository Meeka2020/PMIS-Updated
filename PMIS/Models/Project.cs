using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;

namespace PMIS.Models;

public class Project : IValidatableObject
{
    public const string CancelledStatus = "Cancelled";
    public const string DeferredStatus = "Deferred";
    [ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();

    public int ProjectID { get; set; }

    [Required, StringLength(40), Display(Name = "Project code")]
    public string ProjectCode { get; set; } = "";

    [Required, StringLength(200), Display(Name = "Project name")]
    public string ProjectName { get; set; } = "";

    [StringLength(4000)]
    public string? Description { get; set; }

    [ModelBinder(BinderType = typeof(ProjectDateBinder))]
    [DataType(DataType.Date), Display(Name = "Start date")]
    public DateTime StartDate { get; set; }

    [ModelBinder(BinderType = typeof(ProjectDateBinder))]
    [DataType(DataType.Date), Display(Name = "End date")]
    public DateTime EndDate { get; set; }

    [Display(Name = "Project manager")]
    public int ManagerID { get; set; }

    [Display(Name = "Team lead")]
    public int? TeamLeadId { get; set; }

    [Required, StringLength(150), Display(Name = "Formation")]
    public string Division { get; set; } = "";

    [Required, StringLength(100)]
    public string Unit { get; set; } = "";

    [Required, StringLength(100)]
    public string Category { get; set; } = "";

    [Required, StringLength(100)]
    public string Team { get; set; } = "";

    [StringLength(200)]
    public string? Sponsor { get; set; }

    [Precision(18, 2), Range(typeof(decimal), "0", "9999999999999999.99")]
    public decimal Budget { get; set; }

    [Precision(5, 2), Range(typeof(decimal), "0", "100"), Display(Name = "Progress (%)")]
    public decimal ProgressPercent { get; set; }

    [Required, StringLength(32), Display(Name = "Status")]
    public string ProjectStatus { get; set; } = "Upcoming";
    public string ProjectStatusLabel => ProjectStatus == "Active" ? "In Progress" : ProjectStatus;

    public int CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime? LastRiskAssessmentAt { get; set; }
    public int BoardPhaseMask { get; set; }
    public const int DefaultTaskAssigneeLimit = 5;
    [Range(1, int.MaxValue), Display(Name = "Maximum assignees per task")]
    public int TaskAssigneeLimit { get; set; } = DefaultTaskAssigneeLimit;
    public string? BoardPhaseNames { get; set; }
    public string? BoardPhaseLayout { get; set; }

    public sealed record BucketLayout(List<int> Order, HashSet<int> Hidden);

    public BucketLayout GetBucketLayout() =>
        string.IsNullOrEmpty(BoardPhaseLayout)
            ? new([], [])
            : JsonSerializer.Deserialize<BucketLayout>(BoardPhaseLayout) ?? new([], []);

    public int? GetTaskBoardPhase(ProjectTask task) =>
        task.BoardPhase ?? (int?)Milestones.FirstOrDefault(milestone => milestone.Id == task.MilestoneId)?.Phase;

    public IReadOnlyList<int> GetBoardPhases()
    {
        var layout = GetBucketLayout();
        var occupied = Tasks.Select(GetTaskBoardPhase).OfType<int>().ToHashSet();
        return layout.Order.Concat(Enum.GetValues<LifecyclePhase>().Cast<int>())
            .Distinct()
            .Where(phase => HasDefaultBoardPhase(phase) && !layout.Hidden.Contains(phase) || occupied.Contains(phase))
            .ToArray();
    }

    public Dictionary<int, string> GetBoardPhaseNames() =>
        string.IsNullOrEmpty(BoardPhaseNames)
            ? new()
            : JsonSerializer.Deserialize<Dictionary<LifecyclePhase, string>>(BoardPhaseNames) ?.ToDictionary(entry => (int)entry.Key, entry => entry.Value) ?? new();

    public bool HasBoardPhase(int phase) =>
        HasDefaultBoardPhase(phase) && !GetBucketLayout().Hidden.Contains(phase);

    private bool HasDefaultBoardPhase(int phase) =>
        !Enum.IsDefined((LifecyclePhase)phase) ? GetBoardPhaseNames().ContainsKey(phase) : ((LifecyclePhase)phase is LifecyclePhase.Initiation or LifecyclePhase.Planning
            or LifecyclePhase.Execution or LifecyclePhase.Closure ||
            (BoardPhaseMask & (1 << (int)phase)) != 0 || Milestones.Any(milestone => (int?)milestone.Phase == phase));

    public List<ProjectTask> Tasks { get; set; } = [];
    public bool AllTasksCompleted => Tasks.Any(task => task.Status == ProjectTask.CompletedStatus) &&
        Tasks.All(task => task.Status is ProjectTask.CompletedStatus or ProjectTask.CancelledStatus);
    public List<ProjectMilestone> Milestones { get; set; } = [];
    public List<ProjectUpdate> Updates { get; set; } = [];

    public static decimal CalculateTaskProgress(int completed, int total) =>
        total == 0 ? 0 : Math.Round(100m * completed / total, 2);

    public decimal TaskProgress => CalculateTaskProgress(
        Tasks.Count(task => task.Status == ProjectTask.CompletedStatus), Tasks.Count);

    public string? TaskProgressUnavailableLabel => ProjectStatus switch
    {
        ProjectCharter.Draft => "Awaiting charter approval",
        "Upcoming" => "Project has not started",
        _ => null
    };

    public static IReadOnlyList<string> Statuses { get; } =
        ["Draft", "Upcoming", "Active", "Delayed", DeferredStatus, "Completed"];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate == default || EndDate == default || EndDate.Date < StartDate.Date)
            yield return new ValidationResult("Provide a start date and an end date on or after it.", [nameof(EndDate)]);

        if (!Statuses.Contains(ProjectStatus))
            yield return new ValidationResult("Select a valid project status.", [nameof(ProjectStatus)]);
    }
}
