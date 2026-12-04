using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Notifications;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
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
using Cdns.Application.Security;
using Cdns.Infrastructure.Services;
using Cdns.Infrastructure.Services.Cusdec;
using Cdns.Infrastructure.Services.Dashboard;
using Cdns.Infrastructure.Services.Notifications;
using Cdns.Infrastructure.Services.Profile;
using Cdns.Infrastructure.Services.Subscriptions;
using Cdns.Infrastructure.Services.Support;
using Cdns.Infrastructure.Sync;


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
        services.AddHttpClient<ICloudflareTurnstileVerifier, CloudflareTurnstileVerifier>();
        services.AddScoped<ISignupService, SignupService>();

        var useFake = environment.IsDevelopment() || configuration.GetValue<bool>("Ereg:UseFake");
        if (useFake)
            services.AddScoped<IEregService, FakeEregService>();
        else
            services.AddScoped<IEregService, ClosedEregService>();

         // ---- eReg sync reader (master-member sync) ----
        // "MariaDb" → real eReg (Customs server only; connection string from secrets/env).
        // "Fake" or Development → fixed test rows (laptops can't reach eReg).
        // Anything else → NOT registered: the sync job refuses to start, so production
        // can never silently run on fake data.
        services.Configure<EregSyncOptions>(configuration.GetSection(EregSyncOptions.SectionName));
        var eregSyncSource = configuration.GetValue<string>($"{EregSyncOptions.SectionName}:Source");
        if (string.Equals(eregSyncSource, "MariaDb", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IEregTradeUserSource, MariaDbEregTradeUserSource>();
        else if (environment.IsDevelopment()
                 || string.Equals(eregSyncSource, "Fake", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IEregTradeUserSource, FakeEregTradeUserSource>();



        services.AddScoped<IEmailService, LoggingEmailService>();
        services.AddScoped<IAuthResultIssuer, MemberLoginSessionIssuer>();
        services.AddScoped<ILoginService, LoginService>();
        services.AddScoped<IMasterActivationService, MasterActivationService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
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
        services.AddScoped<CusDecSubscriptionScope>();
        services.AddScoped<ICusDecService, CusDecService>();
        services.AddScoped<IContainerService, ContainerService>();

        // Member-portal "other sections": notifications, support, settings.
        services.AddScoped<INotificationService, NotificationService>();
        services.AddSingleton<SupportContentCache>();
        services.AddScoped<ISupportService, SupportService>();
        services.AddSingleton<IProfileImageStorage, FileSystemProfileImageStorage>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<EregMasterMemberWriter>();
        services.AddScoped<EregSyncRunner>();

        return services;
    }
}
