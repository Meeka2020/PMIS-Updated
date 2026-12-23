using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Data;

public class PMISDbContext(DbContextOptions<PMISDbContext> options)
    : IdentityDbContext<User, IdentityRole<int>, int>(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectCharter> ProjectCharters => Set<ProjectCharter>();
    public DbSet<CharterDecision> CharterDecisions => Set<CharterDecision>();
    public DbSet<ProjectDecision> ProjectDecisions => Set<ProjectDecision>();
    public DbSet<ProjectDateChange> ProjectDateChanges => Set<ProjectDateChange>();
    public DbSet<MilestoneDateRequest> MilestoneDateRequests => Set<MilestoneDateRequest>();
    public DbSet<PhaseReview> PhaseReviews => Set<PhaseReview>();
    public DbSet<PhaseEvidenceDocument> PhaseEvidenceDocuments => Set<PhaseEvidenceDocument>();
    public DbSet<ProjectTask> Tasks => Set<ProjectTask>();
    public DbSet<TaskWorkUpdate> TaskWorkUpdates => Set<TaskWorkUpdate>();
    public DbSet<ProjectMilestone> Milestones => Set<ProjectMilestone>();
    public DbSet<ProjectUpdate> Updates => Set<ProjectUpdate>();
    public DbSet<InventoryResource> InventoryResources => Set<InventoryResource>();
    public DbSet<ResourceRequest> ResourceRequests => Set<ResourceRequest>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<AccountActivity> AccountActivities => Set<AccountActivity>();
    public DbSet<WorkspaceSettings> WorkspaceSettings => Set<WorkspaceSettings>();
    public DbSet<ProjectIssue> ProjectIssues => Set<ProjectIssue>();
    public DbSet<IssueUpdate> IssueUpdates => Set<IssueUpdate>();
    public DbSet<ProjectRisk> ProjectRisks => Set<ProjectRisk>();
    public DbSet<ProjectRiskInputs> RiskInputs => Set<ProjectRiskInputs>();
    public DbSet<ProjectDependency> ProjectDependencies => Set<ProjectDependency>();
    public DbSet<RiskUpdate> RiskUpdates => Set<RiskUpdate>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<ProjectRiskInputs>().HasKey(input => input.ProjectId);
        builder.Entity<ProjectRiskInputs>().HasOne<Project>().WithOne()
            .HasForeignKey<ProjectRiskInputs>(input => input.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProjectRiskInputs>().Property(input => input.ActualCost).HasPrecision(18, 2);
        builder.Entity<ProjectRiskInputs>().Property(input => input.AllocatedHours).HasPrecision(10, 2);
        builder.Entity<ProjectRiskInputs>().Property(input => input.AvailableHours).HasPrecision(10, 2);
        builder.Entity<ProjectDependency>().HasOne<Project>().WithMany()
            .HasForeignKey(item => item.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProjectRisk>().HasIndex(risk => new { risk.ProjectId, risk.SignalKey })
            .IsUnique().HasFilter("[SignalKey] IS NOT NULL");
        builder.Entity<PhaseReview>().HasOne(review => review.Project).WithMany()
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PhaseReview>().HasIndex(review => new { review.ProjectId, review.Phase })
            .IsUnique().HasFilter("[Status] <> N'Rejected'");
        builder.Entity<PhaseReview>().HasMany(review => review.Documents).WithOne()
            .HasForeignKey(document => document.PhaseReviewId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProjectCharter>().HasKey(charter => charter.ProjectId);
        builder.Entity<CharterDecision>().HasIndex(decision => new { decision.SponsorId, decision.DecidedAt });
        builder.Entity<ProjectDecision>().HasIndex(decision => new { decision.ProjectId, decision.Kind, decision.TargetId })
            .IsUnique().HasFilter("[Status] = N'Submitted'");
        builder.Entity<ProjectDateChange>().HasOne<Project>().WithMany().HasForeignKey(item => item.ProjectId);
        builder.Entity<MilestoneDateRequest>().HasOne<ProjectMilestone>().WithMany().HasForeignKey(item => item.MilestoneId);
        builder.Entity<MilestoneDateRequest>().HasIndex(item => item.MilestoneId)
            .IsUnique().HasFilter("[Status] = N'Submitted'");
        builder.Entity<ProjectCharter>().HasOne(charter => charter.Project).WithOne()
            .HasForeignKey<ProjectCharter>(charter => charter.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProjectRisk>().HasOne(risk => risk.Project).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProjectRisk>().HasOne<ProjectIssue>().WithMany()
            .HasForeignKey(risk => risk.LinkedIssueId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProjectIssue>().HasOne(issue => issue.Project).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProjectIssue>().HasQueryFilter(issue => issue.DeletedAt == null);
        builder.Entity<AccountActivity>().HasIndex(activity => activity.OccurredAt);
        builder.Entity<WorkspaceSettings>().Property(settings => settings.Id).ValueGeneratedNever();
        builder.Entity<Project>().HasIndex(project => project.ProjectCode).IsUnique();
        builder.Entity<Project>().HasOne<User>().WithMany().HasForeignKey(project => project.ManagerID)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Project>().HasOne<User>().WithMany().HasForeignKey(project => project.TeamLeadId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.Entity<ProjectTask>().HasOne<ProjectMilestone>().WithMany()
            .HasForeignKey(task => task.MilestoneId).OnDelete(DeleteBehavior.NoAction);
        builder.Entity<ProjectTask>().HasQueryFilter(task => task.DeletedAt == null);
        builder.Entity<ProjectUpdate>().HasOne<ProjectTask>().WithMany()
            .HasForeignKey(update => update.TaskId).OnDelete(DeleteBehavior.NoAction);
        builder.Entity<ProjectUpdate>().HasOne<ProjectMilestone>().WithMany()
            .HasForeignKey(update => update.MilestoneId).OnDelete(DeleteBehavior.NoAction);
        builder.Entity<ProjectMilestone>().HasOne<User>().WithMany()
            .HasForeignKey(milestone => milestone.OwnerId).OnDelete(DeleteBehavior.NoAction);
        builder.Entity<ProjectTask>().HasOne<User>().WithMany().HasForeignKey(task => task.AssigneeId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ProjectTaskAssignee>().ToTable("TaskAssignees").HasKey(item => new { item.TaskId, item.UserId });
        builder.Entity<TaskChecklistItem>().ToTable("TaskChecklistItems");
        builder.Entity<TaskComment>().ToTable("TaskComments");
        builder.Entity<TaskComment>().HasQueryFilter(comment => comment.DeletedAt == null);
        builder.Entity<TaskWorkUpdate>().HasOne<ProjectTask>().WithMany().HasForeignKey(item => item.TaskId);
        builder.Entity<TaskWorkUpdate>().HasIndex(item => new { item.TaskId, item.CreatedAt, item.Id });
        builder.Entity<TaskWorkUpdate>().HasIndex(item => item.SubmissionKey).IsUnique()
            .HasFilter("[SubmissionKey] IS NOT NULL");
        builder.Entity<ProjectTask>().HasMany(task => task.Checklist).WithOne()
            .HasForeignKey(item => item.TaskId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProjectTask>().HasMany(task => task.Comments).WithOne()
            .HasForeignKey(item => item.TaskId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProjectTask>().HasMany(task => task.AdditionalAssignees).WithOne()
            .HasForeignKey(item => item.TaskId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProjectTaskAssignee>().HasOne<User>().WithMany()
            .HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<InventoryResource>().HasIndex(resource => new { resource.Name, resource.Location }).IsUnique();
        builder.Entity<InventoryResource>().ToTable(table => table.HasCheckConstraint("CK_InventoryResources_Stock",
            "[Stock] >= 0 AND [Allocated] >= 0 AND [InUse] >= 0 AND [Allocated] <= [Stock] - [InUse]"));
        builder.Entity<ResourceRequest>().HasOne(request => request.Project).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ResourceRequest>().HasOne(request => request.Resource).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ResourceRequest>().HasOne(request => request.RequestedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ResourceRequest>().ToTable(table => table.HasCheckConstraint("CK_ResourceRequests_Quantity", "[Quantity] BETWEEN 1 AND 1000000"));
        builder.Entity<StockMovement>().HasOne(movement => movement.Resource).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<StockMovement>().HasOne(movement => movement.Request).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<StockMovement>().ToTable(table => table.HasCheckConstraint("CK_StockMovements_Quantity", "[Quantity] BETWEEN 1 AND 1000000"));
    }
}
