using Microsoft.EntityFrameworkCore;
using PMIS.Models;

namespace PMIS.Data;

public class AccountActivityWriter(IServiceScopeFactory scopes, ILogger<AccountActivityWriter> logger)
{
    public async Task RecordAsync(AccountActivityKind kind, int? userId = null)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PMISDbContext>();
        db.AccountActivities.Add(new AccountActivity { Kind = kind, UserId = userId, OccurredAt = DateTime.UtcNow });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception)
        {
            logger.LogWarning(exception, "PMIS could not record account activity {ActivityKind}.", kind);
        }
    }
}
