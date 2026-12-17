using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Data;

public static class PhaseApprovalGate
{
    private static readonly LifecyclePhase[] DeliveryPhases =
        [LifecyclePhase.Initiation, LifecyclePhase.Planning, LifecyclePhase.Execution, LifecyclePhase.Closure];

    public static async Task<string?> BlockReasonAsync(this PMISDbContext db, int projectId, int? boardPhase, int? milestoneId)
    {
        var phase = milestoneId is int id
            ? await db.Milestones.Where(milestone => milestone.Id == id && milestone.ProjectId == projectId)
                .Select(milestone => (int?)milestone.Phase).SingleOrDefaultAsync() ?? boardPhase
            : boardPhase;
        if (!phase.HasValue) return null;
        var preceding = DeliveryPhases.TakeWhile(item => (int)item < phase.Value).ToArray();
        if (preceding.Length == 0 || !DeliveryPhases.Contains((LifecyclePhase)phase.Value)) return null;

        var unapproved = await db.Milestones.Where(milestone =>
                milestone.ProjectId == projectId && milestone.Phase.HasValue &&
                preceding.Contains(milestone.Phase.Value) &&
                db.Tasks.Any(task => task.ProjectId == projectId && task.MilestoneId == milestone.Id) &&
                !db.PhaseReviews.Any(review => review.ProjectId == projectId && review.Phase == milestone.Phase &&
                    review.Status == PhaseReview.Approved))
            .OrderBy(milestone => milestone.Phase).Select(milestone => milestone.Phase).FirstOrDefaultAsync();
        return unapproved is null ? null : $"PMO approval for {unapproved} is required before work can progress in this phase.";
    }
}
