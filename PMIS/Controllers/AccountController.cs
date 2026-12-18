using Microsoft.AspNetCore.Authorization;
using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using PMIS.Data;
using PMIS.Models;

namespace PMIS.Controllers;

public class AccountController(
    UserManager<User> users, SignInManager<User> signIn, PMISDbContext db,
    AccountActivityWriter activity, ILogger<AccountController> logger, RoleManager<IdentityRole<int>> roles) : Controller
{
    [AllowAnonymous, SponsorAccess]
    public IActionResult Login(string? returnUrl) => View(new LoginForm { ReturnUrl = returnUrl });

    [AllowAnonymous, HttpPost, SponsorAccess]
    public async Task<IActionResult> Login(LoginForm form)
    {
        if (!ModelState.IsValid)
            return View(form);

        var account = await users.FindByNameAsync(form.Username);
        var result = account is null || account.IsDeactivated
            ? Microsoft.AspNetCore.Identity.SignInResult.Failed
            : await signIn.PasswordSignInAsync(account, form.Password, false, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            await activity.RecordAsync(AccountActivityKind.SignIn, account!.Id);
            if (Url.IsLocalUrl(form.ReturnUrl)) return LocalRedirect(form.ReturnUrl);
            var accountRoles = await users.GetRolesAsync(account);
            if (accountRoles.Contains(Role.ProjectSponsor)) return RedirectToAction("Index", "Dashboard");
            if (accountRoles.Contains(Role.PmoOfficer)) return RedirectToAction("PhaseReviews", "Projects");
            if (Role.ProjectRoles.Split(',').Any(accountRoles.Contains))
                return RedirectToAction("Index", "Dashboard");
            return RedirectToAction(accountRoles.Contains(Role.SystemAdministrator) ? nameof(Users) : nameof(Profile));
        }

        await activity.RecordAsync(result.IsLockedOut ? AccountActivityKind.SignInLocked : AccountActivityKind.SignInFailed);
        ModelState.AddModelError("", "Sign-in failed. Check your credentials or try again later.");
        return View(form);
    }

    [HttpGet, AllowAnonymous, SponsorAccess, ActionName(nameof(Logout))]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult ConfirmLogout() =>
        User.Identity?.IsAuthenticated == true ? View("Logout") : RedirectToAction(nameof(Login));

    [Authorize, HttpPost, SponsorAccess]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [SponsorAccess]
    public IActionResult Denied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    [Authorize, SponsorAccess, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Profile()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["Roles"] = await users.GetRolesAsync(user);
        ViewData["CanChangePassword"] = CanChangePassword(user);
        return View(user);
    }

    private bool CanChangePassword(User account) =>
        account.MustChangePassword || Role.AccountAdministrators.Split(',').Any(User.IsInRole);

    [Authorize, HttpGet, SponsorAccess, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Password()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!CanChangePassword(user)) return Forbid();
        ViewData["PasswordSetupRequired"] = user.MustChangePassword;
        return View(new PasswordForm());
    }

    [Authorize, HttpPost, SponsorAccess, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Password(PasswordForm form)
    {
        var user = await users.GetUserAsync(User);
        if (user == null)
            return Challenge();
        if (!CanChangePassword(user)) return Forbid();
        ViewData["PasswordSetupRequired"] = user.MustChangePassword;
        if (form.CurrentPassword == form.NewPassword)
            ModelState.AddModelError(nameof(form.NewPassword), "Choose a different password.");
        if (!ModelState.IsValid)
            return View(form);

        user.MustChangePassword = false;
        var result = await users.ChangePasswordAsync(user, form.CurrentPassword, form.NewPassword);
        if (!result.Succeeded)
        {
            AddErrors(result);
            return View(form);
        }

        await signIn.RefreshSignInAsync(user);
        await activity.RecordAsync(AccountActivityKind.PasswordChanged, user.Id);
        TempData["Notice"] = "Password changed.";
        if (User.IsInRole(Role.ProjectSponsor)) return RedirectToAction("Index", "Dashboard");
        return RedirectToAction(User.IsInRole(Role.SystemAdministrator) && !Role.ProjectRoles.Split(',').Any(User.IsInRole)
            ? nameof(Users) : nameof(Profile));
    }

    [Authorize(Roles = Role.AccountManagers)]
    public async Task<IActionResult> Users(string? search, string? role, int page = 1)
    {
        var allAccounts = db.Users.AsNoTracking();
        var accounts = allAccounts;
        var now = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var totals = await allAccounts.GroupBy(user => user.IsDeactivated ? "Deactivated" : user.LockoutEnabled && user.LockoutEnd > now
                ? "Locked" : user.MustChangePassword ? "Setup pending" : "Active")
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Status, row => row.Count);
        var queryMilliseconds = stopwatch.ElapsedMilliseconds;
        search = search?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
            accounts = accounts.Where(user => (user.UserName != null && user.UserName.Contains(search)) ||
                (user.Email != null && user.Email.Contains(search)) ||
                (user.Division != null && user.Division.Contains(search)));

        var memberships = from membership in db.UserRoles
                          join accountRole in db.Roles on membership.RoleId equals accountRole.Id
                          where accountRole.Name != null
                          select new { membership.UserId, Name = accountRole.Name! };
        if (role?.StartsWith("rank:", StringComparison.Ordinal) == true &&
            int.TryParse(role.AsSpan("rank:".Length), out var rankValue) && Enum.IsDefined((JcfRank)rankValue))
        {
            var rank = (JcfRank)rankValue;
            accounts = accounts.Where(user => user.PersonnelType == PersonnelType.PoliceOfficer && user.PoliceRank == rank);
        }
        else if (!string.IsNullOrWhiteSpace(role))
            accounts = accounts.Where(user => memberships.Any(group => group.UserId == user.Id && group.Name == role));

        const int pageSize = 5;
        var matchingUsers = await accounts.CountAsync();
        page = Math.Clamp(page, 1, matchingUsers == 0 ? 1 : (matchingUsers - 1) / pageSize + 1);
        var rows = await accounts.OrderBy(user => user.UserName).ThenBy(user => user.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var accountIds = rows.Select(user => user.Id).ToArray();
        var groups = await memberships.Where(membership => accountIds.Contains(membership.UserId)).ToListAsync();
        var roleTotals = await memberships.GroupBy(membership => membership.Name)
            .Select(group => new { RoleName = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.RoleName, row => row.Count);
        var roleCounts = Role.All.Select(name => new AdministrationCount(name, roleTotals.GetValueOrDefault(name))).ToArray();
        var divisions = await allAccounts.GroupBy(user => user.Division == null || user.Division == "" ? "Unassigned" : user.Division)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key)
            .Select(group => new AdministrationCount(group.Key!, group.Count())).ToListAsync();

        IReadOnlyDictionary<AccountActivityKind, int> signIns = new Dictionary<AccountActivityKind, int>();
        IReadOnlyList<AdministrationActivity> recent = [];
        var activityAvailable = true;
        try
        {
            var events = db.AccountActivities.AsNoTracking();
            var start = now.UtcDateTime.AddDays(-7);
            signIns = await events.Where(item => item.OccurredAt >= start &&
                    (item.Kind == AccountActivityKind.SignIn || item.Kind == AccountActivityKind.SignInFailed ||
                     item.Kind == AccountActivityKind.SignInLocked))
                .GroupBy(item => item.Kind).Select(group => new { Kind = group.Key, Count = group.Count() })
                .ToDictionaryAsync(row => row.Kind, row => row.Count);
            recent = await events.Where(item => item.UserId != null)
                .OrderByDescending(item => item.OccurredAt).ThenByDescending(item => item.Id).Take(5)
                .Select(item => new AdministrationActivity(item.Kind,
                    allAccounts.Where(user => user.Id == item.UserId).Select(user => user.UserName).FirstOrDefault(),
                    item.OccurredAt)).ToListAsync();
        }
        catch (SqlException exception)
        {
            activityAvailable = false;
            logger.LogWarning(exception, "The Administration page could not query account activity.");
        }
        return View(new AdministrationViewModel(rows, groups.ToLookup(group => group.UserId, group => group.Name),
            roleCounts, divisions, recent, signIns, totals.Values.Sum(), totals.GetValueOrDefault("Active"),
            totals.GetValueOrDefault("Setup pending"), totals.GetValueOrDefault("Locked"), totals.GetValueOrDefault("Deactivated"), now,
            queryMilliseconds, activityAvailable, search, role, matchingUsers, page, pageSize));
    }

    [Authorize(Roles = Role.AccountManagers)]
    public IActionResult CreateUser() => View(new NewUserForm());

    [Authorize(Roles = Role.AccountAdministrators), HttpGet]
    public Task<IActionResult> EditUser(int id) => EditUserCore(id, null);

    [Authorize(Roles = Role.AccountAdministrators), HttpPost]
    public async Task<IActionResult> SetAccountActivation(int id, bool? activate, string? version)
    {
        if (activate is null || string.IsNullOrEmpty(version)) return BadRequest();
        var account = await users.FindByIdAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (account is null) return NotFound();
        var accountRoles = await users.GetRolesAsync(account);
        if (users.GetUserId(User) == account.Id.ToString() || accountRoles.Contains(Role.Administrator) ||
            !accountRoles.All(AssignableRoles(User).Contains))
            return Forbid();
        if (account.ConcurrencyStamp != version)
            return Conflict("This account changed. Reload the User directory before trying again.");
        var deactivate = !activate.Value;
        if (account.IsDeactivated == deactivate) return RedirectToAction(nameof(Users));

        account.IsDeactivated = deactivate;
        var update = await users.UpdateSecurityStampAsync(account);
        if (!update.Succeeded)
        {
            TempData["Error"] = string.Join(" ", update.Errors.Select(error => error.Description));
            return RedirectToAction(nameof(Users));
        }
        await activity.RecordAsync(activate.Value ? AccountActivityKind.AccountActivated : AccountActivityKind.AccountDeactivated, id);
        TempData["Notice"] = activate.Value ? "Account activated." : "Account deactivated.";
        return RedirectToAction(nameof(Users));
    }

    [Authorize(Roles = Role.AccountAdministrators), HttpPost]
    public Task<IActionResult> EditUser(int id, EditUserForm form) => EditUserCore(id, form);

    private async Task<IActionResult> EditUserCore(int id, EditUserForm? form)
    {
        var account = await db.Users.FindAsync(id);
        if (account is null) return NotFound();
        var currentRoles = await users.GetRolesAsync(account);
        if (currentRoles.Contains(Role.Administrator) || users.GetUserId(User) == id.ToString() ||
            !User.IsInRole(Role.Administrator) && currentRoles.Any(role => !AssignableRoles(User).Contains(role)))
            return Forbid();

        var permittedRoles = AssignableRoles(User).Where(role => role != Role.Administrator).ToArray();
        var formations = FormationDirectory.Names
            .Concat(string.IsNullOrWhiteSpace(account.Division) ? [] : new[] { account.Division })
            .Distinct(StringComparer.Ordinal).ToArray();
        ViewData["AccountId"] = id;
        ViewData["AccountName"] = account.UserName;
        ViewData["EditableRoles"] = permittedRoles;
        ViewData["EditableFormations"] = formations;
        if (form is null)
            return View(nameof(EditUser), new EditUserForm
            {
                RoleName = currentRoles.Count == 1 ? currentRoles[0] : "",
                Username = account.UserName ?? "",
                FullName = account.FullName,
                Email = account.Email,
                PersonnelType = account.PersonnelType,
                PoliceRank = account.PoliceRank,
                PersonnelNumber = account.PersonnelNumber,
                Division = account.Division,
                Version = account.ConcurrencyStamp
            });

        if (form.Version != account.ConcurrencyStamp)
            return Conflict("This account changed. Reopen Edit user before saving.");
        if (!permittedRoles.Contains(form.RoleName))
            ModelState.AddModelError(nameof(form.RoleName), "Choose an available PMIS role.");
        if (form.Division is not null && !formations.Contains(form.Division, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(form.Division), "Choose a formation from the list.");
        if (form.PersonnelType == PersonnelType.PoliceOfficer && !form.PoliceRank.HasValue)
            ModelState.AddModelError(nameof(form.PoliceRank), "Choose a JCF rank for the police officer.");
        if (form.PersonnelType.HasValue && string.IsNullOrWhiteSpace(form.PersonnelNumber))
            ModelState.AddModelError(nameof(form.PersonnelNumber), "Enter the regulation or employment number.");
        else
            ValidateEmploymentNumber(form.PersonnelType, form.PersonnelNumber);
        if (!ModelState.IsValid) return View(nameof(EditUser), form);

        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = IdentityResult.Success;
        if (!await roles.RoleExistsAsync(form.RoleName))
            result = await roles.CreateAsync(new IdentityRole<int>(form.RoleName));
        if (result.Succeeded && !currentRoles.Contains(form.RoleName))
            result = await users.AddToRoleAsync(account, form.RoleName);
        var previousRoles = currentRoles.Where(role => role != form.RoleName).ToArray();
        if (result.Succeeded && previousRoles.Length > 0)
            result = await users.RemoveFromRolesAsync(account, previousRoles);
        if (result.Succeeded)
        {
            account.UserName = form.Username.Trim();
            account.FullName = string.IsNullOrWhiteSpace(form.FullName) ? null : form.FullName.Trim();
            if (!string.Equals(account.Email, form.Email?.Trim(), StringComparison.Ordinal))
            {
                account.Email = form.Email?.Trim();
                account.EmailConfirmed = false;
            }
            account.PersonnelType = form.PersonnelType;
            account.PoliceRank = form.PersonnelType == PersonnelType.PoliceOfficer ? form.PoliceRank : null;
            account.PersonnelNumber = form.PersonnelNumber?.Trim();
            account.Division = form.Division;
            result = await users.UpdateSecurityStampAsync(account);
        }
        if (!result.Succeeded)
        {
            AddErrors(result);
            return View(nameof(EditUser), form);
        }
        await transaction.CommitAsync();
        await activity.RecordAsync(AccountActivityKind.AccountEdited, id);
        logger.LogInformation("Administrator {AdministratorId} updated account {AccountId}.",
            users.GetUserId(User), id);
        TempData["Notice"] = "User updated. Ask the user to sign out and sign in again.";
        return RedirectToAction(nameof(Users));
    }

    [Authorize(Roles = Role.AccountAdministrators), HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> ResetUserPassword(int id) => ResetUserPasswordCore(id, null);

    [Authorize(Roles = Role.AccountAdministrators), HttpPost, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> ResetUserPassword(int id, ResetPasswordForm form) => ResetUserPasswordCore(id, form);

    private async Task<IActionResult> ResetUserPasswordCore(int id, ResetPasswordForm? form)
    {
        var account = await db.Users.FindAsync(id);
        if (account is null)
            return NotFound();
        if (users.GetUserId(User) == id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            return RedirectToAction(nameof(Password));
        if (!User.IsInRole(Role.Administrator) &&
            (await users.GetRolesAsync(account)).Any(role => !AssignableRoles(User).Contains(role)))
            return Forbid();

        ViewData["AccountId"] = id;
        ViewData["AccountName"] = account.UserName;
        if (form is null || !ModelState.IsValid)
            return View(nameof(ResetUserPassword), form ?? new ResetPasswordForm());

        var token = await users.GeneratePasswordResetTokenAsync(account);
        account.MustChangePassword = true;
        account.AccessFailedCount = 0;
        account.LockoutEnd = null;
        var result = await users.ResetPasswordAsync(account, token, form.Password);
        if (!result.Succeeded)
        {
            AddErrors(result);
            return View(nameof(ResetUserPassword), new ResetPasswordForm());
        }

        await activity.RecordAsync(AccountActivityKind.PasswordReset, account.Id);
        logger.LogInformation("Administrator {AdministratorId} reset the password for account {AccountId}.",
            users.GetUserId(User), id);
        TempData["Notice"] = "Temporary password set. The user must change it at sign-in.";
        return RedirectToAction(nameof(Users));
    }

    [Authorize(Roles = Role.AccountManagers), HttpPost]
    public async Task<IActionResult> CreateUser(NewUserForm form)
    {
        if (!AssignableRoles(User).Contains(form.RoleName))
            ModelState.AddModelError(nameof(form.RoleName), "Choose an available role.");
        if (!string.IsNullOrWhiteSpace(form.Division) && !FormationDirectory.Names.Contains(form.Division, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(form.Division), "Choose a formation from the list.");
        if (form.PersonnelType == PersonnelType.PoliceOfficer && !form.PoliceRank.HasValue)
            ModelState.AddModelError(nameof(form.PoliceRank), "Choose a JCF rank for the police officer.");
        ValidateEmploymentNumber(form.PersonnelType, form.PersonnelNumber);
        if (!ModelState.IsValid)
            return View(form);

        var user = new User
        {
            UserName = form.Username,
            FullName = string.IsNullOrWhiteSpace(form.FullName) ? null : form.FullName.Trim(),
            Email = form.Email,
            Division = form.Division?.Trim(),
            PersonnelType = form.PersonnelType,
            PoliceRank = form.PersonnelType == PersonnelType.PoliceOfficer ? form.PoliceRank : null,
            PersonnelNumber = form.PersonnelNumber!.Trim()
        };
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await roles.RoleExistsAsync(form.RoleName))
        {
            var roleResult = await roles.CreateAsync(new IdentityRole<int>(form.RoleName));
            if (!roleResult.Succeeded)
            {
                AddErrors(roleResult);
                return View(form);
            }
        }
        var result = await users.CreateAsync(user, form.Password);
        if (result.Succeeded)
            result = await users.AddToRoleAsync(user, form.RoleName);
        if (!result.Succeeded)
        {
            AddErrors(result);
            return View(form);
        }

        await transaction.CommitAsync();
        await activity.RecordAsync(AccountActivityKind.AccountCreated, user.Id);
        TempData["Notice"] = "User created.";
        return RedirectToAction(nameof(Users));
    }

    public static IEnumerable<string> AssignableRoles(System.Security.Claims.ClaimsPrincipal principal)
        => principal.IsInRole(Role.Administrator) ? Role.All : principal.IsInRole(Role.SystemAdministrator)
            ? Role.All.Where(role => role is not (Role.Administrator or Role.SystemAdministrator or Role.CommandingOfficer))
            : [Role.Staff, Role.Manager];

    [Authorize(Roles = Role.AccountAdministrators), HttpGet]
    public async Task<IActionResult> Settings()
    {
        var settings = await db.WorkspaceSettings.AsNoTracking().SingleAsync(item => item.Id == WorkspaceSettings.WorkspaceId);
        if (settings.UpdatedById is int accountId)
        {
            ViewData["SettingsUpdatedBy"] = await db.Users.AsNoTracking().Where(account => account.Id == accountId)
                .Select(account => account.FullName ?? account.UserName).SingleOrDefaultAsync();
        }
        return View(settings);
    }

    [Authorize(Roles = Role.AccountAdministrators), HttpPost]
    public async Task<IActionResult> Settings([Bind("DefaultTaskAssigneeLimit,TeamCanSubmitDeliverables,TeamCanLogTaskIssues,Version")] WorkspaceSettings form)
    {
        if (!ModelState.IsValid) return View(form);
        if (!int.TryParse(users.GetUserId(User), out var accountId)) return Forbid();
        var settings = await db.WorkspaceSettings.SingleAsync(item => item.Id == WorkspaceSettings.WorkspaceId);
        if (form.Version != settings.Version) return Conflict("Settings changed. Open the page again before saving.");
        settings.DefaultTaskAssigneeLimit = form.DefaultTaskAssigneeLimit;
        settings.TeamCanSubmitDeliverables = form.TeamCanSubmitDeliverables;
        settings.TeamCanLogTaskIssues = form.TeamCanLogTaskIssues;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedById = accountId;
        settings.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("Settings changed. Open the page again before saving."); }
        await activity.RecordAsync(AccountActivityKind.SettingsUpdated, accountId);
        TempData["Notice"] = "Workspace settings saved.";
        return RedirectToAction(nameof(Settings));
    }

    private void ValidateEmploymentNumber(PersonnelType? type, string? personnelNumber)
    {
        var number = personnelNumber?.Trim();
        if (type == PersonnelType.Civilian && (number is not { Length: 5 } || !number.All(char.IsAsciiDigit)))
            ModelState.TryAddModelError(nameof(NewUserForm.PersonnelNumber), "Enter a five-digit employment number.");
    }

    private void AddErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
            ModelState.AddModelError("", error.Description);
    }
}
