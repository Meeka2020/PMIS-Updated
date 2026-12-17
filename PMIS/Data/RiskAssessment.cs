using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Data;

public sealed class RiskAssessment(PMISDbContext db)
{
    private sealed record Signal(int ProjectId, RiskKind Kind, string Module, int RecordId,
        string Title, string Reason, int Likelihood, int Impact, string Rule = "", int? KeyRecordId = null)
    {
        public string Key => $"{(int)Kind}/{KeyRecordId ?? RecordId}/{Rule}";
    }

    public async Task<int> RunAsync(IQueryable<Project> scope, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = N'PMIS.RiskAssessment', @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 5000;
            IF @result < 0 THROW 50000, 'Another risk assessment is running.', 1;
            """, cancellationToken);

        var now = DateTime.UtcNow;
        var today = now.AddHours(-5).Date; // Jamaica observes UTC-05:00 year-round.
        var date = DateOnly.FromDateTime(today);
        var projects = await scope.AsNoTracking().Select(project => new
            { project.ProjectID, project.Budget, project.ProjectStatus }).ToListAsync(cancellationToken);
        var activeIds = projects.Where(project => project.ProjectStatus is "Upcoming" or "Active" or "Delayed")
            .Select(project => project.ProjectID).ToHashSet();
        var projectIds = scope.Select(project => project.ProjectID);
        var active = scope.Where(project => project.ProjectStatus == "Upcoming" ||
            project.ProjectStatus == "Active" || project.ProjectStatus == "Delayed").Select(project => project.ProjectID);
        var signals = new List<Signal>();

        var lateTasks = await db.Tasks.AsNoTracking().Where(task => active.Contains(task.ProjectId) &&
            task.Status != ProjectTask.CompletedStatus && task.EndDate < today)
            .Select(task => new { task.Id, task.ProjectId, task.Subject, task.EndDate, task.Priority })
            .ToListAsync(cancellationToken);
        foreach (var task in lateTasks)
        {
            var days = (today - task.EndDate.Date).Days;
            var impact = task.Priority switch { "Urgent" => 5, "High" => 4, "Low" => 2, _ => 3 };
            signals.Add(new(task.ProjectId, RiskKind.Schedule, "Tasks", task.Id, $"Schedule risk · {task.Subject}",
                $"TASK-{task.Id:D3} is overdue by {days} day(s). Task priority is {task.Priority}.",
                days >= 7 ? 4 : 2, impact));
        }

        var milestones = await db.Milestones.AsNoTracking().Where(milestone => active.Contains(milestone.ProjectId) &&
            milestone.TargetDate < date)
            .Select(milestone => new { milestone.Id, milestone.ProjectId, milestone.Title, milestone.TargetDate,
                Linked = db.Tasks.Count(task => task.MilestoneId == milestone.Id),
                Done = db.Tasks.Count(task => task.MilestoneId == milestone.Id && task.Status == ProjectTask.CompletedStatus),
                milestone.Completed }).ToListAsync(cancellationToken);
        foreach (var milestone in milestones.Where(row => row.Linked > 0 ? row.Done < row.Linked : !row.Completed))
            signals.Add(new(milestone.ProjectId, RiskKind.MilestoneDelay, "Milestones", milestone.Id,
                $"Milestone delay · {milestone.Title}", $"The milestone was due {milestone.TargetDate:dd MMM yyyy} and remains incomplete.",
                4, 4));

        var shortages = await db.ResourceRequests.AsNoTracking().Where(request => active.Contains(request.ProjectId) &&
            request.Status == ResourceRequestStatus.Pending &&
            request.Quantity > request.Resource.Stock - request.Resource.Allocated - request.Resource.InUse)
            .Select(request => new { request.ProjectId, request.Id, request.Resource.Name, request.Quantity,
                Available = request.Resource.Stock - request.Resource.Allocated - request.Resource.InUse })
            .ToListAsync(cancellationToken);
        foreach (var request in shortages)
            signals.Add(new(request.ProjectId, RiskKind.Resource, "Resource requests", request.Id,
                $"Resource shortfall · {request.Name}", $"REQ-{request.Id} needs {request.Quantity:N0} unit(s) and {request.Available:N0} are available.",
                4, 3, "stock"));

        var issues = await db.ProjectIssues.AsNoTracking().Where(issue => active.Contains(issue.ProjectId) &&
            (issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress) && issue.Severity >= IssueSeverity.High)
            .Select(issue => new { issue.ProjectId, issue.Id, issue.Title, issue.ReportedAt, issue.Severity })
            .ToListAsync(cancellationToken);
        foreach (var issue in issues.Where(issue => issue.Severity == IssueSeverity.Critical && issue.ReportedAt < now.AddDays(-7)))
            signals.Add(new(issue.ProjectId, RiskKind.Operational, "Issues", issue.Id,
                $"Operational risk · {issue.Title}", $"Critical issue #{issue.Id} has been unresolved for more than seven days.",
                5, 5, "critical"));
        foreach (var group in issues.Where(issue => issue.Severity == IssueSeverity.High).GroupBy(issue => issue.ProjectId))
        {
            var high = group.OrderBy(issue => issue.Id).ToArray();
            if (high.Length < 2) continue;
            var ids = string.Join(", ", high.Take(10).Select(issue => $"#{issue.Id}"));
            signals.Add(new(group.Key, RiskKind.Operational, "Issue register", group.Key,
                "Operational risk · Multiple high severity issues",
                $"{high.Length:N0} high severity issues remain unresolved ({ids}{(high.Length > 10 ? ", and more" : "")}).",
                4, 4, "high"));
        }

        var budgets = projects.ToDictionary(project => project.ProjectID, project => project.Budget);
        var inputs = await db.RiskInputs.AsNoTracking().Where(input => active.Contains(input.ProjectId))
            .ToListAsync(cancellationToken);
        foreach (var input in inputs)
        {
            if (input.AllocatedHours is decimal allocated && input.AvailableHours is decimal available && allocated > available)
                signals.Add(new(input.ProjectId, RiskKind.Resource, "Project resource plan", input.ProjectId,
                    "Resource risk · Overallocated hours", $"{allocated:0.##} hours are allocated and {available:0.##} are available.",
                    4, 4, "hours"));

            var baseline = budgets[input.ProjectId];
            if (input.ActualCost is not decimal actual || actual <= baseline) continue;
            var variance = baseline > 0 ? (actual - baseline) / baseline : (decimal?)null;
            var details = variance is decimal rate ? $" The overrun is {rate:P1}." : "";
            signals.Add(new(input.ProjectId, RiskKind.Budget, "Project budget", input.ProjectId,
                "Budget risk · Actual costs exceed the baseline",
                $"Actual cost is J${actual:N2} against a baseline of J${baseline:N2}.{details}",
                5, variance is null or > 0.10m ? 5 : 3));
        }

        var reviews = await db.PhaseReviews.AsNoTracking().Where(review => active.Contains(review.ProjectId) &&
            !db.PhaseReviews.Any(later => later.ProjectId == review.ProjectId && later.Phase == review.Phase &&
                later.Id > review.Id && (later.Status == PhaseReview.Approved || later.Status == PhaseReview.Rejected)) &&
            review.Status == PhaseReview.Rejected)
            .Select(review => new { review.ProjectId, review.Id, review.Phase }).ToListAsync(cancellationToken);
        foreach (var review in reviews)
            signals.Add(new(review.ProjectId, RiskKind.Quality, "Phase reviews", review.Id,
                $"Quality risk · {review.Phase} evidence rejected", $"The latest {review.Phase} review (#{review.Id}) was rejected.",
                4, 4, KeyRecordId: (int)review.Phase));

        var dependencies = await db.ProjectDependencies.AsNoTracking().Where(item => active.Contains(item.ProjectId) &&
            !item.Delivered && item.PlannedDelivery < date).ToListAsync(cancellationToken);
        foreach (var item in dependencies)
            signals.Add(new(item.ProjectId, RiskKind.Dependency, "External dependencies", item.Id,
                $"Dependency risk · {item.Title}", $"External deliverable #{item.Id} was due {item.PlannedDelivery:dd MMM yyyy} and is still pending.",
                4, 4));

        var existing = await db.ProjectRisks.Where(risk => projectIds.Contains(risk.ProjectId) && risk.SignalKey != null)
            .ToDictionaryAsync(risk => (risk.ProjectId, risk.SignalKey!), cancellationToken);
        var detected = new HashSet<(int, string)>();
        foreach (var signal in signals)
        {
            var key = (signal.ProjectId, signal.Key);
            detected.Add(key);
            if (!existing.TryGetValue(key, out var risk))
            {
                risk = new ProjectRisk { ProjectId = signal.ProjectId, SignalKey = signal.Key,
                    Kind = signal.Kind, ReportedAt = now, DueDate = today.AddDays(7) };
                risk.History.Add(SystemNote(now, "Risk condition detected."));
                db.ProjectRisks.Add(risk);
            }
            if (risk.SystemClosedAt.HasValue)
            {
                risk.SystemClosedAt = null;
                risk.Status = RiskStatus.Open;
                risk.Disposition = RiskDisposition.UnderReview;
                risk.DueDate = today.AddDays(7);
                risk.History.Add(SystemNote(now, "Risk condition detected again."));
            }
            var title = signal.Title.Length > 200 ? signal.Title[..200] : signal.Title;
            if (risk.Title != title || risk.Description != signal.Reason || risk.Likelihood != signal.Likelihood ||
                risk.ImpactScore != signal.Impact || risk.SourceRecordId != signal.RecordId)
                risk.Version = Guid.NewGuid();
            risk.Title = title;
            risk.Description = signal.Reason;
            risk.Likelihood = signal.Likelihood;
            risk.ImpactScore = signal.Impact;
            risk.SourceModule = signal.Module;
            risk.SourceRecordId = signal.RecordId;
        }
        foreach (var (key, risk) in existing)
        {
            if (detected.Contains(key) || risk.SystemClosedAt.HasValue) continue;
            risk.Status = RiskStatus.Closed;
            risk.SystemClosedAt = now;
            risk.Version = Guid.NewGuid();
            risk.History.Add(SystemNote(now, activeIds.Contains(risk.ProjectId)
                ? "Risk condition cleared." : "Project left the assessment scope."));
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.Where(project => active.Contains(project.ProjectID))
            .ExecuteUpdateAsync(update => update.SetProperty(project => project.LastRiskAssessmentAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return signals.Count;
    }

    private static RiskUpdate SystemNote(DateTime now, string note) =>
        new() { Author = "PMIS", PostedAt = now, Note = note };
}

public sealed class RiskAssessmentWorker(IServiceScopeFactory scopes, ILogger<RiskAssessmentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PMISDbContext>();
                await scope.ServiceProvider.GetRequiredService<RiskAssessment>().RunAsync(db.Projects, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogError(error, "Automatic PMIS risk assessment failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
