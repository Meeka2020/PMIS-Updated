using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class ProjectMilestone
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project? Project { get; set; }
    [Display(Name = "Milestone owner")]
    public int? OwnerId { get; set; }

    [Display(Name = "Lifecycle phase")]
    public LifecyclePhase? Phase { get; set; }

    [Required, StringLength(200), Display(Name = "Milestone name")]
    public string Title { get; set; } = "";

    [DataType(DataType.Date), Display(Name = "Target date")]
    [Microsoft.AspNetCore.Mvc.ModelBinder(BinderType = typeof(ProjectDateBinder))]
    public DateOnly TargetDate { get; set; }

    public bool Completed { get; set; }
    [StringLength(24)] public string? WorkStatus { get; set; }

    [ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();

    public bool MatchesTaskPhase(int? boardPhase) =>
        boardPhase is null or >= 100 || (int?)Phase == boardPhase;

    public static decimal? CalculateProgress(int completedTasks, int linkedTasks) =>
        linkedTasks == 0 ? null : PMIS.Models.Project.CalculateTaskProgress(completedTasks, linkedTasks);

    public string StatusOn(DateOnly today) =>
        WorkStatus ?? (Completed ? "Completed" : TargetDate < today ? "Overdue" : "Upcoming");

    public string StatusOn(DateOnly today, IReadOnlyList<ProjectTask> tasks) =>
        StatusOn(today, tasks.Count(task => task.Status != ProjectTask.CancelledStatus),
            tasks.Count(task => task.Status == ProjectTask.CompletedStatus),
            tasks.Any(task => task.Status is not ("Not Started" or ProjectTask.CancelledStatus)));

    public string StatusOn(DateOnly today, int taskCount, int completedTasks, bool started)
    {
        if (WorkStatus is not null) return WorkStatus;
        if (taskCount == 0) return StatusOn(today);
        if (taskCount == completedTasks) return "Completed";
        if (TargetDate < today) return "Overdue";
        return started ? "In progress" : "Upcoming";
    }
}

public enum LifecyclePhase
{
    [Display(Name = "Business Case")] BusinessCase = 1,
    [Display(Name = "Project Charter")] ProjectCharter = 2,
    Initiation = 3,
    Planning = 4,
    Execution = 5,
    [Display(Name = "Monitoring and Control")] MonitoringAndControl = 6,
    Closure = 7,
    [Display(Name = "Benefits Realization")] BenefitsRealization = 8
}

public static class ProjectLifecycle
{
    public static bool IsDeliveryPhase(LifecyclePhase phase) =>
        phase is LifecyclePhase.Initiation or LifecyclePhase.Planning or
            LifecyclePhase.Execution or LifecyclePhase.MonitoringAndControl;
}
