using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PMIS.Models;

namespace PMIS.Data;

internal static class MsbDemoDatabase
{
    public static async Task InitializeAsync(
        IServiceProvider services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connection = new SqlConnectionStringBuilder(configuration.GetConnectionString("PMISConnection"));
        if (!environment.IsDevelopment()
            || !string.Equals(connection.DataSource, @"(localdb)\MSSQLLocalDB", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(connection.InitialCatalog, "PMIS_MsbDemo", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Use the PMIS_MsbDemo LocalDB database in Development.");
        }

        var password = configuration["MsbDemo:Password"];
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Set MsbDemo__Password to a new local demo password.");

        await DatabaseSetup.InitializeAsync(services, configuration, createAdministrator: false);
        var db = services.GetRequiredService<PMISDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if (await db.Set<Project>().AnyAsync() || await db.Set<User>().AnyAsync())
            throw new InvalidOperationException("PMIS_MsbDemo already contains projects or accounts.");

        await using var stream = typeof(MsbDemoDatabase).Assembly
            .GetManifestResourceStream("PMIS.Data.MsbDemoSnapshot.sql")
            ?? throw new InvalidOperationException("The MSB demo snapshot is missing.");
        using var reader = new StreamReader(stream);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = await reader.ReadToEndAsync();
        await command.ExecuteNonQueryAsync();

        var users = services.GetRequiredService<UserManager<User>>();
        foreach (var account in await users.Users.ToListAsync())
        {
            var result = await users.AddPasswordAsync(account, password);
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));
        }

        await transaction.CommitAsync();
        Console.WriteLine("Installed the MSB demo snapshot.");
    }
}
