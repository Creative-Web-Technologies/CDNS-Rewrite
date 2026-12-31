using Microsoft.Extensions.DependencyInjection.Extensions;
using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Application.Email;
using Cdns.Infrastructure.Email;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Activity;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Services.AdminPortal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Cdns.Application.Features.Signup;
using Cdns.Application.Feature.Container;
using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Feature.Notifications;
using Cdns.Application.Feature.Profile;
using Cdns.Application.Feature.Support;
using Cdns.Application.Feature.EmployeeAccounts;
using Cdns.Application.Security;
using Cdns.Infrastructure.Services;
using Cdns.Infrastructure.Services.Cusdec;
using Cdns.Infrastructure.Services.Dashboard;
using Cdns.Infrastructure.Services.Notifications;
using Cdns.Infrastructure.Services.Profile;
using Cdns.Infrastructure.Services.Subscriptions;
using Cdns.Infrastructure.Services.Support;
using Cdns.Infrastructure.Sync;
using Cdns.Infrastructure.Services.Members;


namespace Cdns.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Default is not configured.");
        }

        services.AddSingleton<UtcDateTimeOffsetInterceptor>();
        services.AddSingleton<UtcDateTimeOffsetCommandInterceptor>();
        services.AddDbContext<CdnsDbContext>((sp, options) =>
            options.UseNpgsql(connectionString)
                   .UseSnakeCaseNamingConvention()
                   .AddInterceptors(
                       sp.GetRequiredService<UtcDateTimeOffsetInterceptor>(),
                       sp.GetRequiredService<UtcDateTimeOffsetCommandInterceptor>()));

        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        // In-memory auth limits (OTP codes, signup passes, single-use tickets). Singletons over the
        // shared IMemoryCache so counts hold across requests; each store locks its own updates.
        services.AddMemoryCache();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<OtpChallengeStore>();
        services.AddSingleton<SignupPassStore>();
        services.AddSingleton<AuthTicketStore>();
        services.AddHttpClient<ICloudflareTurnstileVerifier, CloudflareTurnstileVerifier>(client =>
            client.Timeout = TimeSpan.FromSeconds(8));
        services.AddScoped<ISignupService, SignupService>();

        services.AddEreg(configuration, environment);
        services.AddEmail(configuration);
        services.AddScoped<IAuthResultIssuer, MemberLoginSessionIssuer>();
        services.AddScoped<IMemberActivityLogger, MemberActivityLogger>();
        // Singleton: its line limit and name-tag key are shared by every request.
        services.AddSingleton<RefusedLoginLog>();
        // Attempt counter and lock on member_users (survives restarts, shared by instances).
        services.AddScoped<ILoginLockoutStore, LoginLockoutStore>();
        services.AddSingleton<EmailedCodeSender>();
        services.AddScoped<ILoginOtpService, LoginOtpService>();
        services.AddScoped<ILoginService, LoginService>();
        services.AddScoped<IMasterActivationService, MasterActivationService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<IEmployeeAccountService, EmployeeAccountService>();
        services.AddScoped<IAsycudaSyncService, AsycudaSyncService>();
        services.AddScoped<CusDecSyncProcessor>();
        services.AddScoped<IMemberDashboardService, MemberDashboardService>();
        services.AddScoped<ICompanyDashboardService, CompanyDashboardService>();
        services.AddScoped<IMemberSubscriptionService, MemberSubscriptionService>();
        services.AddScoped<IMemberSubscriptionRequestService, MemberSubscriptionRequestService>();

        services.AddSingleton<IBusinessClock, ColomboBusinessClock>();
        services.AddScoped<IMemberSubscriptionKeyService, MemberSubscriptionKeyService>();
        services.AddScoped<ISubscriptionAccessService, SubscriptionAccessService>();
        services.AddScoped<IMasterSubscriptionRequestService, MasterSubscriptionRequestService>();
        services.AddScoped<IMasterSubscriptionService, MasterSubscriptionService>();
        services.AddScoped<IMasterMemberService, MasterMemberService>();
        services.AddScoped<CusDecSubscriptionScope>();
        services.AddScoped<ICusDecService, CusDecService>();
        services.AddScoped<ICusDecAutoCompleteService, CusDecAutoCompleteService>();
        services.AddScoped<IContainerService, ContainerService>();

        // Member-portal "other sections": notifications, support, settings.
        services.AddScoped<INotificationService, NotificationService>();
        services.AddSingleton<SupportContentCache>();
        services.AddScoped<ISupportService, SupportService>();
        services.AddSingleton<IProfileImageStorage, FileSystemProfileImageStorage>();
        services.AddScoped<IProfileService, ProfileService>();

        return services;
    }

    /// <summary>Registers the one eReg service <see cref="EregSetup"/> chose for this environment.</summary>
    private static void AddEreg(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var setup = EregSetup.From(configuration, environment);
        services.AddSingleton(setup);

        switch (setup.Mode)
        {
            case EregMode.Fake:
                services.AddScoped<IEregService, FakeEregService>();
                break;
            case EregMode.Real:
                services.AddHttpClient<IEregService, EregService>(client => client.Timeout = EregSetup.Timeout)
                    // A redirect must not carry the credentials to another address; it counts as unavailable.
                    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
                    // No client logging (address, headers, exceptions): EregService logs the status code only.
                    .RemoveAllLoggers();
                break;
            default:
                services.AddScoped<IEregService, ClosedEregService>();
                break;
        }
    }

    /// <summary>
    /// SMTP options (bound from "Smtp" and validated when sending) and the mail service. Shared
    /// by the API and the Worker; with Smtp:Enabled=false nothing is required, so the Worker starts.
    /// </summary>
    private static IServiceCollection AddEmail(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SmtpOptions>()
            .Bind(configuration.GetSection(SmtpOptions.SectionName));
        services.AddSingleton<SmtpOptionsValidator>();
        services.AddSingleton<ISmtpTransport, SmtpClientTransport>();
        services.AddSingleton<IMailService, MailService>();
        return services;
    }
}
