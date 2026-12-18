using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Data;

public static class PhaseEvidenceReader
{
    public static async Task<GeneratedPhaseEvidence> ReadPhaseEvidenceAsync(this PMISDbContext db, Project project,
        LifecyclePhase phase, DateTime capturedAt)
    {
        var today = DateOnly.FromDateTime(JamaicaTime.FromUtc(capturedAt).Date);
        var projectId = project.ProjectID;
        var milestones = await db.Milestones.AsNoTracking().Where(item => item.ProjectId == projectId)
            .OrderBy(item => item.TargetDate).ThenBy(item => item.Id).ToListAsync();
        var tasks = await db.Tasks.AsNoTracking().Where(item => item.ProjectId == projectId)
            .OrderBy(item => item.Id).ToListAsync();
        var linked = tasks.ToLookup(task => task.MilestoneId);
        PhaseEvidenceMilestone EvidenceMilestone(ProjectMilestone milestone)
        {
            var linkedTasks = linked[milestone.Id].ToArray();
            return new(milestone.Title, milestone.TargetDate, milestone.StatusOn(today, linkedTasks),
                linkedTasks.Count(task => task.Status == ProjectTask.CompletedStatus), linkedTasks.Length);
        }

        var phaseMilestones = milestones.Where(item => item.Phase == phase).Select(EvidenceMilestone).ToArray();
        var scopes = milestones.ToDictionary(item => item.Id, item => item.Phase);
        var allMilestones = milestones.Select(EvidenceMilestone).ToArray();
        var projectWide = phase is LifecyclePhase.MonitoringAndControl or LifecyclePhase.Closure;
        var evidenceMilestones = projectWide ? allMilestones : phaseMilestones;
        var unassignedTasks = tasks.Where(task => task.BoardPhase is null &&
            (task.MilestoneId is not int id || scopes.GetValueOrDefault(id) is null)).ToArray();
        var projectWork = new PhaseEvidenceProjectWork(
            allMilestones.Count(milestone => milestone.Status == ProjectTask.CompletedStatus), allMilestones.Length,
            tasks.Count(task => task.Status == ProjectTask.CompletedStatus), tasks.Count,
            unassignedTasks.Length, unassignedTasks.Count(task => task.Status == ProjectTask.CompletedStatus));
        var scopedTasks = projectWide ? tasks : tasks.Where(task =>
            (task.MilestoneId is int id ? scopes.GetValueOrDefault(id) : null) is { } milestonePhase
                ? milestonePhase == phase
                : task.BoardPhase == (int)phase).ToList();
        var evidenceTasks = scopedTasks.Select(task => new PhaseEvidenceTask($"TASK-{task.Id:D3}", task.Subject, task.Status)).ToArray();
        var resources = await db.ResourceRequests.AsNoTracking().Where(request => request.ProjectId == projectId)
            .OrderBy(request => request.Id).Select(request => new PhaseEvidenceResource(
                request.Resource.Name, request.Quantity, request.Status, request.AllocationType)).ToListAsync();
        var inputs = await db.RiskInputs.AsNoTracking().SingleOrDefaultAsync(input => input.ProjectId == projectId);
        var projectRisks = await db.ProjectRisks.AsNoTracking().Where(risk => risk.ProjectId == projectId && risk.SignalKey == null)
            .OrderBy(risk => risk.Id).ToListAsync();
        var projectIssues = await db.ProjectIssues.AsNoTracking().Where(issue => issue.ProjectId == projectId)
            .OrderBy(issue => issue.Id).ToListAsync();
        var risks = projectRisks.Select(risk => new PhaseEvidenceRegisterItem(risk.Reference, risk.Title,
            risk.Priority.ToString(), risk.StatusLabel)).ToArray();
        var issues = projectIssues.Select(issue => new PhaseEvidenceRegisterItem($"Issue #{issue.Id}", issue.Title,
            issue.Severity.ToString(), issue.StatusLabel)).ToArray();
        var update = await db.Updates.AsNoTracking().Where(item => item.ProjectId == projectId)
            .OrderByDescending(item => item.UpdatedOn).ThenByDescending(item => item.Id)
            .Select(item => new PhaseEvidenceUpdate(item.UpdatedOn, item.Highlights, item.Risks, item.Issues, item.NextSteps))
            .FirstOrDefaultAsync();

        var completedMilestones = evidenceMilestones.Count(item => item.Status == ProjectTask.CompletedStatus);
        var completedTasks = evidenceTasks.Count(item => item.Status == ProjectTask.CompletedStatus);
        var requiredMilestones = evidenceMilestones.Count(item => item.Status != ProjectDecision.Cancelled);
        var requiredTasks = evidenceTasks.Count(item => item.Status != ProjectTask.CancelledStatus);
        var openRisks = projectRisks.Count(risk => risk.Status != RiskStatus.Closed);
        var openIssues = projectIssues.Count(issue => issue.IsOpen);
        var assigned = resources.Count(resource => resource.Status is ResourceRequestStatus.Approved or ResourceRequestStatus.Issued);
        var outstandingResources = resources.Count(resource => resource.Status == ResourceRequestStatus.Pending ||
            resource.AllocationType == ResourceAllocationType.Temporary &&
            resource.Status is ResourceRequestStatus.Approved or ResourceRequestStatus.Issued);
        var actualCost = inputs?.ActualCost;

        var scheduledMilestones = new PhaseEvidenceRequirement("Milestones scheduled",
            $"{evidenceMilestones.Length} recorded", evidenceMilestones.Length > 0);
        var scheduledTasks = new PhaseEvidenceRequirement("Tasks scheduled",
            $"{scopedTasks.Count(task => task.StartDate != default && task.EndDate >= task.StartDate)} of {scopedTasks.Count} with valid dates",
            scopedTasks.Count > 0 && scopedTasks.All(task => task.StartDate != default && task.EndDate >= task.StartDate));
        var finishedMilestones = new PhaseEvidenceRequirement("Milestone completion",
            evidenceMilestones.Length == 0 ? "No milestones recorded" : $"{completedMilestones} of {requiredMilestones} required milestones completed",
            evidenceMilestones.Length > 0 && completedMilestones == requiredMilestones);
        var finishedTasks = new PhaseEvidenceRequirement("Task completion",
            evidenceTasks.Length == 0 ? "No tasks recorded" : $"{completedTasks} of {requiredTasks} required tasks completed",
            evidenceTasks.Length > 0 && completedTasks == requiredTasks);
        var weeklyUpdate = new PhaseEvidenceRequirement("Weekly update recorded",
            update is null ? "No update recorded" : update.UpdatedOn.ToString("dd MMM yyyy"), update is not null);
        var spending = new PhaseEvidenceRequirement("Actual cost recorded",
            actualCost is decimal cost ? $"J$ {cost:N2}" : "No actual cost recorded", actualCost.HasValue);

        PhaseEvidenceRequirement[] requirements = phase switch
        {
            LifecyclePhase.Initiation => [scheduledMilestones, scheduledTasks, finishedMilestones],
            LifecyclePhase.Planning =>
            [
                scheduledMilestones, scheduledTasks,
                new("Resource plan recorded", $"{resources.Count} requests, {assigned} assigned",
                    resources.Any(resource => resource.Status is ResourceRequestStatus.Pending or ResourceRequestStatus.Approved or ResourceRequestStatus.Issued) ||
                    inputs is { AllocatedHours: not null, AvailableHours: not null }),
                new("Planned budget recorded", $"J$ {project.Budget:N2}", project.Budget > 0)
            ],
            LifecyclePhase.Execution => [finishedMilestones, finishedTasks, weeklyUpdate],
            LifecyclePhase.MonitoringAndControl =>
            [
                weeklyUpdate, spending,
                new("Risk assessment recorded", $"{openRisks} not closed", project.LastRiskAssessmentAt.HasValue),
                new("Issue status recorded", $"{openIssues} unresolved", issues.Length > 0 || !string.IsNullOrWhiteSpace(update?.Issues))
            ],
            LifecyclePhase.Closure =>
            [
                finishedMilestones, finishedTasks, spending, weeklyUpdate,
                new("No unresolved risks", $"{openRisks} not closed", openRisks == 0),
                new("No unresolved issues", $"{openIssues} unresolved", openIssues == 0),
                new("No outstanding resource returns or requests", $"{outstandingResources} outstanding", outstandingResources == 0)
            ],
            _ => [finishedMilestones, finishedTasks, weeklyUpdate]
        };

        var summary = phase switch
        {
            LifecyclePhase.Initiation => $"Initiation has {evidenceMilestones.Length} milestones and {evidenceTasks.Length} tasks. " +
                $"{completedMilestones} milestones and {completedTasks} tasks are complete.",
            LifecyclePhase.Planning => $"The phase plan contains {evidenceMilestones.Length} milestones and {evidenceTasks.Length} tasks. " +
                $"The project budget is J$ {project.Budget:N2} and {assigned} resource allocations are approved or issued.",
            LifecyclePhase.Execution when evidenceMilestones.Length == 0 && evidenceTasks.Length == 0 =>
                "No milestones or tasks are assigned to Execution. " +
                $"Across the project, {projectWork.CompletedTasks} of {projectWork.Tasks} tasks are complete.",
            LifecyclePhase.Execution => $"Execution has completed {completedMilestones} of {evidenceMilestones.Length} milestones " +
                $"and {completedTasks} of {evidenceTasks.Length} tasks. The project has {assigned} approved or issued resource allocations " +
                $"and {openIssues} unresolved issues.",
            LifecyclePhase.MonitoringAndControl => $"The project has {openRisks} risks not closed and {openIssues} unresolved issues. " +
                $"The latest weekly update is {(update is null ? "unavailable" : update.UpdatedOn.ToString("dd MMM yyyy"))}.",
            LifecyclePhase.Closure => $"Across the project, {completedMilestones} of {evidenceMilestones.Length} milestones and " +
                $"{completedTasks} of {evidenceTasks.Length} tasks are complete. There are {openRisks} risks not closed, " +
                $"{openIssues} unresolved issues, and {outstandingResources} outstanding resource returns or requests.",
            _ => $"In this phase, {completedMilestones} of {evidenceMilestones.Length} milestones and " +
                $"{completedTasks} of {evidenceTasks.Length} tasks are complete."
        };

        var gateMet = phase is LifecyclePhase.Planning or LifecyclePhase.MonitoringAndControl ||
            phaseMilestones.Any(item => item.LinkedTasks > 0) && phaseMilestones.All(item => item.Status == ProjectTask.CompletedStatus);
        return new(capturedAt, summary, projectWide ? "Entire project" : "Current phase", gateMet,
            evidenceMilestones, evidenceTasks, resources, inputs?.AllocatedHours, inputs?.AvailableHours, project.Budget,
            actualCost, project.LastRiskAssessmentAt, risks, issues, update, requirements, projectWide ? null : projectWork);
    }
}
