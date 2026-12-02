using Cdns.Api.Authentication;
using Cdns.Api.Endpoints.Auth;
using Cdns.Api.Endpoints.Dev;
using Cdns.Api.Filters;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Persistence.Seed;
using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddMemoryCache();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowVite", policy =>
    {
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

builder.Services.AddAuthentication(SessionCookieAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionCookieAuthHandler>(
        SessionCookieAuthHandler.SchemeName, _ => { });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("MemberOnly", p => p.RequireClaim("MemberType", "Member"));
    options.AddPolicy("MasterOnly", p => p.RequireClaim("MemberType", "CompanyMasterMember"));
    // Shared CusDec page: either role. The service applies the role-specific
    // ownership scope; this policy only requires an authenticated member of a known type.
    options.AddPolicy("MemberOrMaster", p => p.RequireClaim("MemberType", "Member", "CompanyMasterMember"));
});
builder.Services.AddControllers(options =>
    options.Filters.Add<NullCharacterQueryStringFilter>());

// Fail fast if required secrets are absent — a missing secret means every subscription endpoint returns 500.
if (string.IsNullOrWhiteSpace(builder.Configuration["Cdns:MemberSubscriptionSecret"]))
    throw new InvalidOperationException(
        "Configuration key 'Cdns:MemberSubscriptionSecret' is required. " +
        "Add it to appsettings.Development.json locally (see appsettings.Development.example.json) " +
        "or supply it as the 'Cdns__MemberSubscriptionSecret' environment variable in staging/production.");

var app = builder.Build();

// Fail fast if profile image storage can't be used — a bad path means every
// photo upload fails at runtime. Resolve a relative path against the content
// root (matching FileSystemProfileImageStorage), ensure the folder exists, and
// prove it is writable with a probe file. In production this must point at a
// persistent volume (see README / appsettings.Development.example.json).
{
    var configuredPath = app.Configuration["Cdns:Storage:ProfileImagesPath"];
    if (string.IsNullOrWhiteSpace(configuredPath))
        configuredPath = "uploads/profile-images";

    var resolvedPath = Path.IsPathRooted(configuredPath)
        ? configuredPath
        : Path.Combine(app.Environment.ContentRootPath, configuredPath);

    try
    {
        Directory.CreateDirectory(resolvedPath);
        var probe = Path.Combine(resolvedPath, $".write-test-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(probe, string.Empty);
        File.Delete(probe);
        app.Logger.LogInformation("Profile image storage is ready at {ResolvedPath}", resolvedPath);
    }
    catch (Exception ex)
    {
        app.Logger.LogCritical(ex,
            "Profile image storage path '{ConfiguredPath}' (resolved to '{ResolvedPath}') is not usable. " +
            "Set 'Cdns:Storage:ProfileImagesPath' to a writable folder — a persistent volume in production.",
            configuredPath, resolvedPath);
        throw new InvalidOperationException(
            $"Profile image storage path is not writable: {resolvedPath}", ex);
    }
}

// ForwardedHeaders — must run before all middleware that reads IsHttps / RemoteIpAddress.
// Development: keep loopback defaults only (safe locally).
// Other environments: replace defaults with explicitly configured IPs / CIDRs from appsettings:
//   Proxy:KnownProxies  — array of IP address strings
//   Proxy:KnownNetworks — array of CIDR strings (e.g. "10.0.0.0/8")
var fwdOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};

if (!app.Environment.IsDevelopment())
{
    fwdOptions.KnownProxies.Clear();
    fwdOptions.KnownIPNetworks.Clear();

    foreach (var proxy in app.Configuration.GetSection("Proxy:KnownProxies").Get<string[]>() ?? [])
        if (System.Net.IPAddress.TryParse(proxy, out var ip))
            fwdOptions.KnownProxies.Add(ip);

    foreach (var cidr in app.Configuration.GetSection("Proxy:KnownNetworks").Get<string[]>() ?? [])
        if (System.Net.IPNetwork.TryParse(cidr, out var network))
            fwdOptions.KnownIPNetworks.Add(network);
}

app.UseForwardedHeaders(fwdOptions);

app.UseCors("AllowVite");

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
    await AuthSeedData.SeedAsync(db, hasher);
    await MemberPortalSeedData.SeedAsync(db);

    app.MapOpenApi();

    // Development-only maintenance endpoints (e.g. subscription key backfill).
    // Not registered at all outside Development.
    app.MapDevSubscriptionEndpoints();
}

app.UseHttpsRedirection();

app.MapHealthChecks("/health");
app.MapAuthEndpoints();

app.Run();
