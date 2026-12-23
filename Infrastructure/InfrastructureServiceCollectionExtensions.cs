using App.Core.Ai;
using App.Core.Analytics;
using App.Core.Authentication;
using App.Core.Push;
using App.Core.Scheduling;
using App.Infrastructure.Ai;
using App.Infrastructure.Authentication;
using App.Infrastructure.Notifications;
using App.Infrastructure.Push;
using App.Infrastructure.Scheduling;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        services.Configure<OidcOptions>(configuration.GetSection(OidcOptions.SectionName));
        services.AddHttpClient<IOidcService, OidcService>();

        services.Configure<WebPushOptions>(configuration.GetSection(WebPushOptions.SectionName));
        services.AddHttpClient<IWebPushClient, WebPushClient>();

        services.Configure<GoogleCalendarOptions>(
            configuration.GetSection(GoogleCalendarOptions.SectionName)
        );
        services.PostConfigure<GoogleCalendarOptions>(options =>
        {
            var oidc = configuration.GetSection(OidcOptions.SectionName).Get<OidcOptions>();
            options.ApplyGoogleOidcFallback(oidc);
        });
        services.AddHttpClient<IGoogleCalendarClient, GoogleCalendarClient>();
        services
            .AddHttpClient<IIcsFeedClient, IcsFeedClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false }
            );
        services.AddHostedService<CalendarSyncBackgroundWorker>();
        services.AddHostedService<ScheduleAutoProposeBackgroundWorker>();

        services.AddSingleton<ICoachLlmRequestGate, CoachLlmRequestGate>();
        services.AddHttpClient<ICoachLlmClient, CoachLlmClient>(client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddHostedService<CoachAiBackgroundWorker>();
        services.AddHostedService<CoachNudgeBackgroundWorker>();

        return services;
    }
}
