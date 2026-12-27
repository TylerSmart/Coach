using App.Core.Account;
using App.Core.Ai;
using App.Core.Analytics;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Notifications;
using App.Core.Push;
using App.Core.Scheduling;
using App.Data.Auditing;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddDataServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<RegistrationOptions>(options =>
        {
            var section = configuration.GetSection(RegistrationOptions.SectionName);
            var modeValue = section["Mode"];
            if (Enum.TryParse<RegistrationMode>(modeValue, ignoreCase: true, out var parsedMode))
            {
                options.Mode = parsedMode;
            }

            var allowedEmails = section
                .GetSection("AllowedEmails")
                .GetChildren()
                .Select(c => c.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!)
                .ToArray();
            if (allowedEmails.Length > 0)
            {
                options.AllowedEmails = allowedEmails;
            }

            if (
                bool.TryParse(
                    section["GrantAdminOnOpenRegistration"],
                    out var grantAdminOnOpenRegistration
                )
            )
            {
                options.GrantAdminOnOpenRegistration = grantAdminOnOpenRegistration;
            }
        });
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IPersonalAccessTokenService, PersonalAccessTokenService>();
        services.AddScoped<IMcpOAuthService, McpOAuthService>();
        services.AddScoped<IUserInviteService, UserInviteService>();
        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<IPushNotificationService, PushNotificationService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ICoachPreferencesService, CoachPreferencesService>();
        services.AddScoped<ILifeAreaService, LifeAreaService>();
        services.AddScoped<IGoalService, GoalService>();
        services.AddScoped<IRoutineStackService, RoutineStackService>();
        services.AddScoped<IHabitService, HabitService>();
        services.AddScoped<ITodayService, TodayService>();
        services.AddScoped<ISharingService, SharingService>();
        services.AddScoped<ICoachCalendarEventSyncer, CoachCalendarEventSyncer>();
        services.AddScoped<ICalendarIntegrationService, CalendarIntegrationService>();
        services.AddScoped<IScheduleService, ScheduleService>();
        services.AddScoped<ILlmSettingsService, LlmSettingsService>();
        services.AddScoped<ICoachAiService, CoachAiService>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();

        if (
            string.Equals(
                configuration["UseInMemoryDatabase"],
                "true",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            var inMemoryDbName = configuration["InMemoryDatabaseName"] ?? "App_Testing";
            services.AddDbContext<AppDbContext>(
                (provider, options) =>
                {
                    options.UseInMemoryDatabase(inMemoryDbName);
                    options.AddInterceptors(
                        provider.GetRequiredService<AuditSaveChangesInterceptor>()
                    );
                }
            );

            return services;
        }

        var connectionString =
            ResolveConfiguredConnectionString(configuration)
            ?? throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection is not configured."
            );

        services.AddDbContext<AppDbContext>(
            (provider, options) =>
            {
                options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
                options.AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>());
            }
        );

        return services;
    }

    internal static string? ResolveConfiguredConnectionString(IConfiguration configuration)
    {
        var appName = configuration["App:Name"];
        return FirstConfigured(
            configuration.GetConnectionString("DefaultConnection"),
            configuration["ConnectionString:DefaultConnection"],
            !string.IsNullOrWhiteSpace(appName) ? configuration.GetConnectionString(appName) : null,
            !string.IsNullOrWhiteSpace(appName)
                ? configuration[$"ConnectionString:{appName}"]
                : null
        );
    }

    private static string? FirstConfigured(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (
                !string.IsNullOrWhiteSpace(candidate)
                && !string.Equals(candidate, "REPLACE_ME", StringComparison.OrdinalIgnoreCase)
            )
            {
                return candidate;
            }
        }

        return null;
    }
}
