using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Repositories;

public static class PortfolioQueries
{
    public sealed record MilestoneScheduleEntry(ProjectMilestone Milestone, string ProjectName,
        int ManagerId, int TaskCount, int CompletedTasks, bool Started)
    {
        public PortfolioMilestone ToPortfolioMilestone(DateOnly today, string owner = "") =>
            new(Milestone.ProjectId, ProjectName, Milestone.Title, Milestone.TargetDate.ToDateTime(TimeOnly.MinValue),
                Milestone.StatusOn(today, TaskCount, CompletedTasks, Started), Milestone.Id, owner, CompletedTasks, TaskCount);
    }

    public static IQueryable<MilestoneScheduleEntry> MilestoneSchedule(this IQueryable<Project> projects, DateOnly? earliestDate = null) =>
        from project in projects.AsNoTracking()
        from milestone in project.Milestones
        where !earliestDate.HasValue || milestone.TargetDate >= earliestDate
        orderby milestone.TargetDate, milestone.Id
        select new MilestoneScheduleEntry(milestone, project.ProjectName, project.ManagerID,
            project.Tasks.Count(task => task.MilestoneId == milestone.Id && task.Status != ProjectTask.CancelledStatus),
            project.Tasks.Count(task => task.MilestoneId == milestone.Id && task.Status == ProjectTask.CompletedStatus),
            project.Tasks.Any(task => task.MilestoneId == milestone.Id && task.Status != "Not Started" && task.Status != ProjectTask.CancelledStatus));

    public static async Task<IReadOnlyList<PortfolioMilestone>> UpcomingMilestonesAsync(
        this IQueryable<Project> projects, DateTime today)
    {
        var date = DateOnly.FromDateTime(today);
        var schedule = await projects.MilestoneSchedule(date).ToListAsync();
        return schedule.Select(entry => entry.ToPortfolioMilestone(date)).Where(item => item.IsUpcoming(today)).ToList();
    }

    public static IQueryable<PortfolioProject> Summaries(this IQueryable<Project> projects) =>
        projects.AsNoTracking().Select(project => new PortfolioProject(
            project,
            project.Tasks.Count,
            project.Tasks.Count(task => task.Status == ProjectTask.CompletedStatus),
            project.Tasks.Count(task => task.Status == ProjectTask.OnHoldStatus),
            project.Updates.OrderByDescending(update => update.UpdatedOn).ThenByDescending(update => update.Id)
                .Select(update => update.Risks).FirstOrDefault(),
            project.Updates.OrderByDescending(update => update.UpdatedOn).ThenByDescending(update => update.Id)
                .Select(update => update.Issues).FirstOrDefault(),
            project.Updates.OrderByDescending(update => update.UpdatedOn).ThenByDescending(update => update.Id)
                .Select(update => (DateTime?)update.UpdatedOn).FirstOrDefault()));
}
