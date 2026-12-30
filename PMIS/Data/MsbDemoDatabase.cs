using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PMIS.Models;

namespace PMIS.Data;

internal static class MsbDemoDatabase
{
    internal const string DatabaseName = "PMIS_PortfolioDemo";

    public static async Task InitializeAsync(
        IServiceProvider services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connection = new SqlConnectionStringBuilder(configuration.GetConnectionString("PMISConnection"));
        if (!environment.IsDevelopment()
            || !string.Equals(connection.DataSource, @"(localdb)\MSSQLLocalDB", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(connection.InitialCatalog, DatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Use the PMIS_PortfolioDemo LocalDB database in Development.");
        }

        var password = configuration["MsbDemo:Password"];
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Set MsbDemo__Password to a new local demo password.");

        await DatabaseSetup.InitializeAsync(services, configuration, createAdministrator: false);
        var db = services.GetRequiredService<PMISDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if (await db.Set<Project>().AnyAsync() || await db.Set<User>().AnyAsync())
            throw new InvalidOperationException("PMIS_PortfolioDemo already contains projects or accounts.");

        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        foreach (var file in new[] { "MsbDemoSnapshot.sql", "PortfolioDemoSnapshot.sql" })
        {
            await using var stream = typeof(MsbDemoDatabase).Assembly
                .GetManifestResourceStream($"PMIS.Data.{file}")
                ?? throw new InvalidOperationException($"The demo snapshot {file} is missing.");
            using var reader = new StreamReader(stream);
            command.CommandText = await reader.ReadToEndAsync();
            await command.ExecuteNonQueryAsync();
        }

        var users = services.GetRequiredService<UserManager<User>>();
        foreach (var account in await users.Users.ToListAsync())
        {
            var result = await users.AddPasswordAsync(account, password);
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));
        }

        await transaction.CommitAsync();
        Console.WriteLine("Installed the portfolio demo snapshot.");
    }
}
