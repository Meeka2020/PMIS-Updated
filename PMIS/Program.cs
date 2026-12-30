using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    options.Filters.Add<SaveErrorFilter>();
});
builder.Services.AddDbContext<PMISDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("PMISConnection");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("Configure ConnectionStrings:PMISConnection for SQL Server.");
    options.UseSqlServer(connectionString);
});
builder.Services.AddScoped<ProjectAccess>();
builder.Services.AddSingleton<AccountActivityWriter>();
builder.Services.AddIdentity<User, IdentityRole<int>>(options =>
{
    options.Password.RequiredLength = 8;
    options.Password.RequireLowercase = false;
    options.Lockout.MaxFailedAccessAttempts = 3;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(20);
    options.User.RequireUniqueEmail = true;
}).AddEntityFrameworkStores<PMISDbContext>().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Denied";
    options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
    options.SlidingExpiration = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Events.OnRedirectToLogin = context =>
    {
        var loggingOut = HttpMethods.IsPost(context.Request.Method) &&
            string.Equals(context.Request.RouteValues["controller"] as string, "Account", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(context.Request.RouteValues["action"] as string, "Logout", StringComparison.OrdinalIgnoreCase);
        context.Response.Redirect(loggingOut ? context.Request.PathBase + options.LoginPath : context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnCheckSlidingExpiration = context =>
    {
        context.ShouldRenew = true;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

if (args.Contains("--print-database-schema"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<PMISDbContext>();
    Console.WriteLine(db.Database.GenerateCreateScript());
    return;
}

if (args.Contains("--initialize-msb-demo"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await MsbDemoDatabase.InitializeAsync(scope.ServiceProvider, app.Configuration, app.Environment);
    return;
}

if (args.Contains("--initialize-database") || args.Contains("--initialize-schema"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await DatabaseSetup.InitializeAsync(scope.ServiceProvider, app.Configuration,
        createAdministrator: args.Contains("--initialize-database"));
    return;
}

if (args.Contains("--initialize-resources"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await DatabaseSetup.InitializeResourcesAsync(scope.ServiceProvider.GetRequiredService<PMISDbContext>());
    return;
}

if (args.Contains("--initialize-administration"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await DatabaseSetup.InitializeAdministrationAsync(scope.ServiceProvider.GetRequiredService<PMISDbContext>());
    return;
}

if (args.Contains("--initialize-risks"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<PMISDbContext>();
    await DatabaseSetup.InitializeIssuesAsync(db);
    await DatabaseSetup.InitializeRisksAsync(db);
    return;
}

if (args.Contains("--initialize-issues"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await DatabaseSetup.InitializeIssuesAsync(scope.ServiceProvider.GetRequiredService<PMISDbContext>());
    return;
}

if (args.Contains("--initialize-milestones"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await DatabaseSetup.InitializeMilestonesAsync(scope.ServiceProvider.GetRequiredService<PMISDbContext>());
    return;
}

if (args.Contains("--initialize-project-decisions"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await DatabaseSetup.InitializeProjectDecisionsAsync(scope.ServiceProvider.GetRequiredService<PMISDbContext>());
    return;
}

if (args.Contains("--initialize-project-updates"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await DatabaseSetup.InitializeProjectUpdatesAsync(scope.ServiceProvider.GetRequiredService<PMISDbContext>());
    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    var action = context.Request.RouteValues["action"] as string;
    var controller = context.Request.RouteValues["controller"] as string;
    if (context.User.Identity?.IsAuthenticated == true && controller != null &&
        !string.Equals(action, "Error", StringComparison.OrdinalIgnoreCase))
    {
        var users = context.RequestServices.GetRequiredService<UserManager<User>>();
        var account = await users.GetUserAsync(context.User);
        var securityStamp = context.User.FindFirst(users.Options.ClaimsIdentity.SecurityStampClaimType)?.Value;
        if (account is null || account.IsDeactivated || securityStamp != account.SecurityStamp)
        {
            await context.RequestServices.GetRequiredService<SignInManager<User>>().SignOutAsync();
            context.Response.Redirect(context.Request.PathBase + "/Account/Login");
            return;
        }
        if (account.MustChangePassword && !(string.Equals(controller, "Account", StringComparison.OrdinalIgnoreCase) &&
            new[] { "Password", "Logout" }.Contains(action, StringComparer.OrdinalIgnoreCase)))
        {
            context.Response.Redirect(context.Request.PathBase + "/Account/Password");
            return;
        }
        if (context.User.IsInRole(Role.ProjectSponsor) && !Role.ProjectRoles.Split(',').Any(context.User.IsInRole) &&
            context.GetEndpoint()?.Metadata.GetMetadata<SponsorAccessAttribute>() is null)
        {
            await context.ForbidAsync();
            return;
        }
    }
    await next();
});
app.UseAuthorization();
app.MapStaticAssets().AllowAnonymous();
app.MapControllerRoute("default", "{controller=Dashboard}/{action=Index}/{id?}")
    .WithStaticAssets();
app.Run();
