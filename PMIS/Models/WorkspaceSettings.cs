using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class WorkspaceSettings
{
    public const int WorkspaceId = 1;
    public int Id { get; set; } = WorkspaceId;
    [Range(1, 50), Display(Name = "Default maximum assignees per task")]
    public int DefaultTaskAssigneeLimit { get; set; } = Project.DefaultTaskAssigneeLimit;
    [Display(Name = "Submit deliverables from assigned tasks")]
    public bool TeamCanSubmitDeliverables { get; set; } = true;
    [Display(Name = "Log issues from assigned tasks")]
    public bool TeamCanLogTaskIssues { get; set; } = true;
    public DateTime? UpdatedAt { get; set; }
    public int? UpdatedById { get; set; }
    [ConcurrencyCheck] public Guid Version { get; set; } = Guid.NewGuid();
}
