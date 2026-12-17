namespace PMIS.Models;

public enum AccountActivityKind
{
    SignIn, SignInFailed, SignInLocked, AccountCreated, PasswordChanged, PasswordReset, AccountEdited, SettingsUpdated,
    AccountActivated, AccountDeactivated
}

public class AccountActivity
{
    public long Id { get; set; }
    public AccountActivityKind Kind { get; set; }
    public int? UserId { get; set; }
    public DateTime OccurredAt { get; set; }
}

public record AdministrationCount(string Name, int Count);
public record AdministrationActivity(AccountActivityKind Kind, string? Username, DateTime OccurredAt);

public record AdministrationViewModel(
    IReadOnlyList<User> Accounts,
    ILookup<int, string> AccountRoles,
    IReadOnlyList<AdministrationCount> Roles,
    IReadOnlyList<AdministrationCount> Divisions,
    IReadOnlyList<AdministrationActivity> RecentActivity,
    IReadOnlyDictionary<AccountActivityKind, int> SignIns,
    int TotalUsers,
    int ActiveUsers,
    int PendingUsers,
    int LockedUsers,
    int DeactivatedUsers,
    DateTimeOffset CheckedAt,
    long SqlMilliseconds,
    bool ActivityAvailable,
    string? Search,
    string? SelectedRole,
    int MatchingUsers,
    int Page,
    int PageSize)
{
    public int PageCount => MatchingUsers == 0 ? 1 : (MatchingUsers - 1) / PageSize + 1;
}
