using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Data;

public static class DatabaseSetup
{
    public static Task InitializeResourcesAsync(PMISDbContext db) =>
        ApplySchemaAsync(db, "InitializeResourceSchema.sql");

    public static Task InitializeAdministrationAsync(PMISDbContext db) =>
        ApplySchemaAsync(db, "InitializeAdministrationSchema.sql");

    public static Task InitializeMilestonesAsync(PMISDbContext db) =>
        ApplySchemaAsync(db, "InitializeMilestoneSchema.sql");

    public static Task InitializeIssuesAsync(PMISDbContext db) =>
        ApplySchemaAsync(db, "InitializeIssueSchema.sql");

    public static Task InitializeRisksAsync(PMISDbContext db) =>
        ApplySchemaAsync(db, "InitializeRiskSchema.sql");

    public static Task InitializeProjectDecisionsAsync(PMISDbContext db) =>
        ApplySchemaAsync(db, "InitializeProjectDecisionSchema.sql");

    public static Task InitializeProjectUpdatesAsync(PMISDbContext db) =>
        ApplySchemaAsync(db, "InitializeProjectUpdateSchema.sql");

    private static async Task ApplySchemaAsync(PMISDbContext db, string file)
    {
        await using var stream = typeof(DatabaseSetup).Assembly
            .GetManifestResourceStream($"PMIS.Data.{file}")
            ?? throw new InvalidOperationException($"Database schema script {file} is missing.");
        using var reader = new StreamReader(stream);
        await db.Database.ExecuteSqlRawAsync(await reader.ReadToEndAsync());
    }

    public static async Task InitializeAsync(IServiceProvider services, IConfiguration configuration, bool createAdministrator)
    {
        var db = services.GetRequiredService<PMISDbContext>();
        await db.Database.EnsureCreatedAsync();
        await InitializeResourcesAsync(db);
        await InitializeAdministrationAsync(db);
        await InitializeMilestonesAsync(db);
        await InitializeIssuesAsync(db);
        await InitializeRisksAsync(db);
        await InitializeProjectDecisionsAsync(db);
        await InitializeProjectUpdatesAsync(db);

        var roles = services.GetRequiredService<RoleManager<IdentityRole<int>>>();
        foreach (var name in Role.All)
        {
            if (!await roles.RoleExistsAsync(name))
                RequireSuccess(await roles.CreateAsync(new IdentityRole<int>(name)));
        }

        if (!createAdministrator)
            return;

        var users = services.GetRequiredService<UserManager<User>>();
        var username = configuration["BootstrapAdmin:Username"];
        var password = configuration["BootstrapAdmin:Password"];
        var email = configuration["BootstrapAdmin:Email"];
        if (await users.GetUsersInRoleAsync(Role.Administrator) is { Count: > 0 })
            return;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(email))
            throw new InvalidOperationException("Configure BootstrapAdmin:Username, BootstrapAdmin:Email and BootstrapAdmin:Password.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = new User { UserName = username, Email = email };
        RequireSuccess(await users.CreateAsync(user, password));
        RequireSuccess(await users.AddToRoleAsync(user, Role.Administrator));
        await transaction.CommitAsync();
    }

    private static void RequireSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));
    }
}
