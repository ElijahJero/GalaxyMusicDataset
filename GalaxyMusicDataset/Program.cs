using System.Text.Json;
using System.Text.Json.Serialization;
using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Services;
using GalaxyMusicDataset.Services.Aggregation;
using GalaxyMusicDataset.Services.Api;
using GalaxyMusicDataset.Services.Auth;
using GalaxyMusicDataset.Services.Search;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using GalaxyMusicDataset.Services.Reports;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

var appData = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
Directory.CreateDirectory(appData);
builder.Configuration.AddJsonFile(
    Path.Combine(appData, "user-settings.json"),
    optional: true,
    reloadOnChange: true);
builder.Configuration.AddJsonFile(
    Path.Combine(appData, EmailReportSettingsStore.FileName),
    optional: true,
    reloadOnChange: true);

var dataProtectionKeys = Path.Combine(appData, "keys");
Directory.CreateDirectory(dataProtectionKeys);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeys))
    .SetApplicationName("GalaxyMusicDataset");

builder.Services.AddRazorPages();
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});
builder.Services.AddGalaxyAggregation(builder.Configuration, builder.Environment);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.LogoutPath = "/Logout";
        options.AccessDeniedPath = "/Login";
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.Cookie.Name = "galaxy.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Events.OnRedirectToLogin = context => JsonIfApi(context, StatusCodes.Status401Unauthorized);
        options.Events.OnRedirectToAccessDenied = context => JsonIfApi(context, StatusCodes.Status403Forbidden);
    })
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
        ApiKeyAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
    options.AddPolicy(ApiPolicies.Read, policy =>
    {
        policy.AddAuthenticationSchemes(ApiKeyAuthenticationHandler.SchemeName);
        policy.RequireAuthenticatedUser();
        policy.RequireClaim(ApiKeyScopes.ClaimType, ApiKeyScopes.Read);
    });
    options.AddPolicy(ApiPolicies.Write, policy =>
    {
        policy.AddAuthenticationSchemes(ApiKeyAuthenticationHandler.SchemeName);
        policy.RequireAuthenticatedUser();
        policy.RequireClaim(ApiKeyScopes.ClaimType, ApiKeyScopes.Write);
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    await db.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=5000;");

    var aggregation = scope.ServiceProvider.GetRequiredService<IOptions<AggregationOptions>>().Value;
    if (aggregation.SeedSampleData)
    {
        var seeder = scope.ServiceProvider.GetRequiredService<SampleDataSeeder>();
        await seeder.SeedIfEmptyAsync(SampleDataSeeder.DefaultSample(), CancellationToken.None);
    }

    var librarySearch = scope.ServiceProvider.GetRequiredService<LibrarySearchService>();
    await librarySearch.EnsureCurrentAsync(db, CancellationToken.None);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    // docker-compose exposes HTTP only. Skip redirect unless an HTTPS port is set
    // (otherwise HttpsRedirectionMiddleware logs "Failed to determine the https port").
    if (HttpsPortConfigured())
    {
        app.UseHttpsRedirection();
    }
}
app.UseRouting();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (AnonymousHomeRedirect.ShouldRedirectToDashboard(
            context.Request.Method,
            context.Request.Path.Value,
            context.User.Identity?.IsAuthenticated == true))
    {
        context.Response.Redirect("/Dashboard");
        return;
    }

    await next();
});
app.UseAuthorization();
// MapStaticAssets are endpoints; without this, FallbackPolicy sends CSS/JS to /Login.
app.MapStaticAssets().AllowAnonymous();
app.MapControllers();
app.MapRazorPages().WithStaticAssets();
app.Run();

static Task JsonIfApi(RedirectContext<CookieAuthenticationOptions> context, int statusCode)
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    }

    context.Response.Redirect(context.RedirectUri);
    return Task.CompletedTask;
}

static bool HttpsPortConfigured()
{
    return !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_HTTPS_PORTS"))
           || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_HTTPS_PORT"))
           || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HTTPS_PORT"));
}

public partial class Program;
