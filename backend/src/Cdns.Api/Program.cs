using Cdns.Api.Authentication;
using Cdns.Api.Endpoints.Auth;
using Cdns.Api.Endpoints.Dev;
using Cdns.Api.Filters;
using Cdns.Api.Middleware;
using Cdns.Api.Security;
using Cdns.Application.Feature.EmployeeAccounts;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Persistence.Seed;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.AdminPortal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<LoginAttemptTracker>();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
// API only: it needs Data Protection (below), which the Worker does not register.
builder.Services.AddScoped<IEmployeeAccountService, EmployeeAccountService>();

builder.Services.AddSingleton<AdminSessionBlockList>();

var keyRingPath = builder.Configuration["DataProtection:KeyRingPath"];
if (string.IsNullOrWhiteSpace(keyRingPath))
    keyRingPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtection-Keys");
Directory.CreateDirectory(keyRingPath);
builder.Services
    .AddDataProtection()
    .SetApplicationName("CdnsRewrite")
    .PersistKeysToFileSystem(new DirectoryInfo(keyRingPath));
    builder.Services.AddCdnsRateLimiting(builder.Configuration);
    builder.Services.AddCdnsSecurityHeaders(builder.Configuration);
    // Do not send the "Server: Kestrel" header.
    builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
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

builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = SessionCookieAuthHandler.SchemeName;
        options.DefaultChallengeScheme = SessionCookieAuthHandler.SchemeName;
    })
    .AddScheme<AuthenticationSchemeOptions, SessionCookieAuthHandler>(
        SessionCookieAuthHandler.SchemeName, _ => { })
    .AddCookie("Admin", options =>
    {
        options.Cookie.Name = "cdns_admin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.Path = "/";
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(60);
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            var principal = context.Principal;
            var employeeIdValue = principal?.FindFirstValue("sub")
                ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var portal = principal?.FindFirstValue("portal");
            var sessionId = principal?.FindFirstValue("session_id");
            var loginAtValue = principal?.FindFirstValue("login_at");
            var passwordFingerprint = principal?.FindFirstValue("pwd_fingerprint");

            if (portal != "Admin"
                || string.IsNullOrWhiteSpace(sessionId)
                || !long.TryParse(employeeIdValue, out var employeeId)
                || !long.TryParse(loginAtValue, out var loginAtUnix)
                || string.IsNullOrWhiteSpace(passwordFingerprint))
            {
                context.RejectPrincipal();
                context.HttpContext.Response.Cookies.Delete("cdns_admin");
                return;
            }

            if (!AdminCookieClaims.IsWithinAbsoluteLifetime(loginAtUnix, DateTimeOffset.UtcNow))
            {
                context.RejectPrincipal();
                context.HttpContext.Response.Cookies.Delete("cdns_admin");
                return;
            }

            var blockList = context.HttpContext.RequestServices.GetRequiredService<AdminSessionBlockList>();
            if (blockList.IsBlocked(sessionId))
            {
                context.RejectPrincipal();
                context.HttpContext.Response.Cookies.Delete("cdns_admin");
                return;
            }

            var db = context.HttpContext.RequestServices.GetRequiredService<CdnsDbContext>();
            var user = await db.User
                .Include(candidate => candidate.Employee)
                .AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.EmployeeId == employeeId,
                    context.HttpContext.RequestAborted);

            if (user is null
                || !user.IsActive
                || user.IsSuspended
                || user.Employee.IsDeleted
                || string.IsNullOrWhiteSpace(user.Password))
            {
                context.RejectPrincipal();
                context.HttpContext.Response.Cookies.Delete("cdns_admin");
                return;
            }

            if (!AdminCookieClaims.PasswordFingerprintMatches(user.Password, passwordFingerprint))
            {
                context.RejectPrincipal();
                context.HttpContext.Response.Cookies.Delete("cdns_admin");
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy =>
    {
        policy.AddAuthenticationSchemes("Admin");
        policy.RequireAuthenticatedUser();
        policy.RequireClaim("portal", "Admin");
    });
    options.AddPolicy("MemberOnly", p => p.RequireClaim("MemberType", "Member"));
    options.AddPolicy("MasterOnly", p => p.RequireClaim("MemberType", "CompanyMasterMember"));
    // Shared CusDec page: either role. The service applies the role-specific
    // ownership scope; this policy only requires an authenticated member of a known type.
    options.AddPolicy("MemberOrMaster", p => p.RequireClaim("MemberType", "Member", "CompanyMasterMember"));
});
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "cdns.csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddControllersWithViews(options =>
    options.Filters.Add<NullCharacterQueryStringFilter>());

// Fail fast if required secrets are absent — a missing secret means every subscription endpoint returns 500.
if (string.IsNullOrWhiteSpace(builder.Configuration["Cdns:MemberSubscriptionSecret"]))
    throw new InvalidOperationException(
        "Configuration key 'Cdns:MemberSubscriptionSecret' is required. " +
        "Add it to appsettings.Development.json locally (see appsettings.Development.example.json) " +
        "or supply it as the 'Cdns__MemberSubscriptionSecret' environment variable in staging/production.");

var app = builder.Build();

// Says so when eReg (or, in Development, the fake eReg) is not configured. The API still starts:
// only a Master's first login needs eReg, and it answers "try again later" until this is fixed.
app.Services.GetRequiredService<EregSetup>().LogStartupWarning(app.Logger);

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

    if (fwdOptions.KnownProxies.Count == 0 && fwdOptions.KnownIPNetworks.Count == 0)
        app.Logger.LogWarning(
            "Proxy:KnownProxies and Proxy:KnownNetworks are empty. If a reverse proxy or CDN sits in front " +
            "of this API, every client may share one IP for rate limiting. Configure the proxy addresses.");
}

// Number of proxy hops whose X-Forwarded-For entries are trusted. The framework default is 1.
var forwardLimit = app.Configuration.GetValue("Proxy:ForwardLimit", 1);
if (forwardLimit < 1)
    throw new InvalidOperationException("Proxy:ForwardLimit must be at least 1.");
fwdOptions.ForwardLimit = forwardLimit;

// Order: security headers, forwarded headers, HSTS and HTTPS redirect, CORS, routing,
// the login limiter, authentication, the rate limiter, authorization.
app.UseCdnsSecurityHeaders();
app.UseForwardedHeaders(fwdOptions);
app.UseCdnsHsts(app.Environment);
app.UseHttpsRedirection();
app.UseCors("AllowVite");

// The React build, when it is in wwwroot (the IIS package, see INSTALL.md). Checked once, at startup.
// Without it, as in local development, nothing below is added and only the API is served.
var servesPage = app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists;
var pageFiles = new StaticFileOptions
{
    OnPrepareResponse = file =>
    {
        // index.html names the current script files, so the browser must check it after an update.
        if (file.File.Name == "index.html")
            file.Context.Response.Headers.CacheControl = "no-cache";
    }
};
if (servesPage)
{
    // Before routing, so page files use no session lookup and no rate limit.
    app.UseDefaultFiles();
    app.UseStaticFiles(pageFiles);
}
else if (!app.Environment.IsDevelopment())
{
    app.Logger.LogWarning("wwwroot/index.html was not found, so only the API is served, not the web pages.");
}

app.UseRouting();

// React handles its own addresses, so a refresh on /member/requests must return the page. Not for
// /api, where an unknown address stays 404, nor for file names, so a missing script is 404 too.
// This is not a fallback route: that would match every address and change the API's 404s and 405s.
if (servesPage)
{
    app.UseWhen(
        context => context.GetEndpoint() is null
            && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            && !context.Request.Path.StartsWithSegments("/api")
            && !Path.HasExtension(context.Request.Path),
        page =>
        {
            page.Use((context, next) =>
            {
                context.Request.Path = "/index.html";
                return next(context);
            });
            page.UseStaticFiles(pageFiles);
        });
}
app.UseMiddleware<FailedLoginRateLimitMiddleware>();
app.UseAuthentication();
app.UseRateLimiter();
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
}

// Development-only maintenance and testing endpoints. Maps nothing outside Development.
app.MapDevEndpoints();

app.MapHealthChecks("/health");
app.MapAuthEndpoints();

app.Run();
