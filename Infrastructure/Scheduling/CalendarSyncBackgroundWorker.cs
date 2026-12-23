using App.Core.Scheduling;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.Scheduling;

public sealed class CalendarSyncBackgroundWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<GoogleCalendarOptions> options,
    IHostEnvironment environment,
    ILogger<CalendarSyncBackgroundWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Clamp(options.Value.SyncIntervalMinutes, 1, 120));

        // Delay initial poll slightly so migrations and app startup finish first.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSyncPassAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Calendar background sync pass failed.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunSyncPassAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var calendarService =
            scope.ServiceProvider.GetRequiredService<ICalendarIntegrationService>();
        var userIds = await calendarService.GetActiveSyncUserIdsAsync(cancellationToken);

        foreach (var userId in userIds)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await calendarService.SyncUserCalendarsAsync(userId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Background calendar sync failed for user {UserId}.", userId);
            }
        }
    }
}
