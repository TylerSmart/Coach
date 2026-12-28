using App.Core.Analytics;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Core.Push;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public sealed class NotificationService(
    AppDbContext dbContext,
    IPushNotificationService pushNotificationService,
    ILogger<NotificationService> logger
) : INotificationService
{
    public async Task<NotificationFeedDto> GetFeedAsync(
        Guid userId,
        bool unreadOnly = false,
        int limit = 40,
        CancellationToken cancellationToken = default
    )
    {
        var boundedLimit = Math.Clamp(limit, 1, 100);
        var unreadCount = await dbContext
            .UserNotifications.AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);

        var items = await dbContext
            .UserNotifications.AsNoTracking()
            .Where(n => n.UserId == userId && (!unreadOnly || !n.IsRead))
            .OrderByDescending(n => n.CreatedAt)
            .Take(boundedLimit)
            .Select(n => new UserNotificationDto(
                n.Id,
                n.Type,
                n.Title,
                n.Body,
                n.ActionUrl,
                n.IsRead,
                n.ReadAt,
                n.CreatedAt
            ))
            .ToListAsync(cancellationToken);

        return new NotificationFeedDto(unreadCount, items);
    }

    public Task<int> GetUnreadCountAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    ) =>
        dbContext
            .UserNotifications.AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);

    public async Task MarkReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default
    )
    {
        var notification =
            await dbContext.UserNotifications.FirstOrDefaultAsync(
                n => n.Id == notificationId && n.UserId == userId,
                cancellationToken
            ) ?? throw new NotFoundException($"Notification '{notificationId}' was not found.");

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task MarkAllReadAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var unread = await dbContext
            .UserNotifications.Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(cancellationToken);

        if (unread.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var item in unread)
        {
            item.IsRead = true;
            item.ReadAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<UserNotificationPreferenceDto> GetPreferencesAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await dbContext
            .UserNotificationPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        return prefs is null
            ? new UserNotificationPreferenceDto(
                NotifyOnGeneral: true,
                NotifyOnSystem: true,
                NotifyOnTaskActivity: true,
                NotifyOnSecurity: true,
                EnableWebPush: true,
                QuietHoursStartUtc: null,
                QuietHoursEndUtc: null,
                TimeZoneId: null
            )
            : MapPreferences(prefs);
    }

    public async Task<UserNotificationPreferenceDto> UpdatePreferencesAsync(
        Guid userId,
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.QuietHoursStartUtc.HasValue != request.QuietHoursEndUtc.HasValue)
        {
            throw new DomainValidationException(
                "Both quiet hours start and end UTC hours must be set together.",
                "Invalid quiet hours"
            );
        }

        string? normalizedTimeZoneId = null;
        if (!string.IsNullOrWhiteSpace(request.TimeZoneId))
        {
            var tzCandidate = request.TimeZoneId.Trim();
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(tzCandidate, out _))
            {
                throw new DomainValidationException(
                    $"Time zone '{tzCandidate}' is not recognized.",
                    "Invalid time zone"
                );
            }

            normalizedTimeZoneId = tzCandidate;
        }

        var userExists = await dbContext
            .Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            throw new NotFoundException($"User '{userId}' was not found.");
        }

        var prefs = await dbContext.UserNotificationPreferences.FirstOrDefaultAsync(
            p => p.UserId == userId,
            cancellationToken
        );
        if (prefs is null)
        {
            prefs = new UserNotificationPreference { Id = Guid.NewGuid(), UserId = userId };
            dbContext.UserNotificationPreferences.Add(prefs);
        }

        prefs.NotifyOnGeneral = request.NotifyOnGeneral;
        prefs.NotifyOnSystem = request.NotifyOnSystem;
        prefs.NotifyOnTaskActivity = request.NotifyOnTaskActivity;
        prefs.NotifyOnSecurity = request.NotifyOnSecurity;
        prefs.EnableWebPush = request.EnableWebPush;
        prefs.QuietHoursStartUtc = request.QuietHoursStartUtc;
        prefs.QuietHoursEndUtc = request.QuietHoursEndUtc;
        prefs.TimeZoneId = normalizedTimeZoneId;

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapPreferences(prefs);
    }

    public async Task<bool> SyncTimeZoneIfUnsetAsync(
        Guid userId,
        string timeZoneId,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return false;
        }

        var candidate = timeZoneId.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(candidate, out _))
        {
            return false;
        }

        var userExists = await dbContext
            .Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            return false;
        }

        var prefs = await dbContext.UserNotificationPreferences.FirstOrDefaultAsync(
            p => p.UserId == userId,
            cancellationToken
        );
        if (prefs is null)
        {
            prefs = new UserNotificationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TimeZoneId = candidate,
            };
            dbContext.UserNotificationPreferences.Add(prefs);
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(prefs.TimeZoneId))
        {
            return false;
        }

        prefs.TimeZoneId = candidate;
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<bool> NotifyAsync(
        CreateNotificationInput input,
        CancellationToken cancellationToken = default
    ) => NotifyCoreAsync(input, DateTimeOffset.UtcNow, cancellationToken);

    public async Task<int> NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        BroadcastNotificationInput input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentNullException.ThrowIfNull(input);

        var distinctIds = userIds.Distinct().ToList();
        var created = 0;
        var now = DateTimeOffset.UtcNow;
        foreach (var userId in distinctIds)
        {
            var inserted = await NotifyCoreAsync(
                new CreateNotificationInput(
                    userId,
                    input.Type,
                    input.Title,
                    input.Body,
                    input.ActionUrl,
                    input.DeduplicationKey,
                    input.BridgeToWebPush
                ),
                now,
                cancellationToken
            );
            if (inserted)
            {
                created++;
            }
        }

        return created;
    }

    public async Task<int> NotifyAllUsersAsync(
        BroadcastNotificationInput input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        var userIds = await dbContext
            .Users.AsNoTracking()
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

        return await NotifyUsersAsync(userIds, input, cancellationToken);
    }

    private async Task<bool> NotifyCoreAsync(
        CreateNotificationInput input,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var userExists = await dbContext
            .Users.AsNoTracking()
            .AnyAsync(u => u.Id == input.UserId, cancellationToken);
        if (!userExists)
        {
            return false;
        }

        var prefs = await dbContext
            .UserNotificationPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == input.UserId, cancellationToken);

        if (!IsTypeEnabled(prefs, input.Type))
        {
            return false;
        }

        var dedupKey = string.IsNullOrWhiteSpace(input.DeduplicationKey)
            ? null
            : Truncate(input.DeduplicationKey.Trim(), 200);
        if (dedupKey is not null)
        {
            var exists = await dbContext
                .UserNotifications.AsNoTracking()
                .AnyAsync(
                    n => n.UserId == input.UserId && n.DeduplicationKey == dedupKey,
                    cancellationToken
                );
            if (exists)
            {
                return false;
            }
        }

        var title = Truncate(input.Title.Trim(), 200);
        var body = Truncate(input.Body.Trim(), 1000);
        var actionUrl = string.IsNullOrWhiteSpace(input.ActionUrl)
            ? null
            : Truncate(input.ActionUrl.Trim(), 500);

        var entity = new UserNotification
        {
            Id = Guid.NewGuid(),
            UserId = input.UserId,
            Type = input.Type,
            Title = title,
            Body = body,
            ActionUrl = actionUrl,
            DeduplicationKey = dedupKey,
            IsRead = false,
        };

        dbContext.UserNotifications.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        var coachQuiet = false;
        if (
            input.BridgeToWebPush
            && (prefs?.EnableWebPush ?? true)
            && !IsWithinQuietHours(prefs, now)
        )
        {
            var coachPrefs = await dbContext
                .UserCoachPreferences.AsNoTracking()
                .Where(c => c.UserId == input.UserId)
                .Select(c => new
                {
                    c.TimeZoneId,
                    c.QuietHoursStartLocal,
                    c.QuietHoursEndLocal,
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (coachPrefs is not null)
            {
                var tz = CoachServiceHelpers.ResolveTimeZone(coachPrefs.TimeZoneId);
                var localTime = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, tz).DateTime);
                coachQuiet = CoachNudgeEvaluator.IsWithinQuietHours(
                    localTime,
                    coachPrefs.QuietHoursStartLocal,
                    coachPrefs.QuietHoursEndLocal
                );
            }
        }

        if (
            input.BridgeToWebPush
            && (prefs?.EnableWebPush ?? true)
            && !IsWithinQuietHours(prefs, now)
            && !coachQuiet
        )
        {
            try
            {
                await pushNotificationService.SendToUserAsync(
                    input.UserId,
                    new PushNotificationMessage(
                        title,
                        body,
                        Url: actionUrl,
                        Tag: dedupKey ?? $"app-{input.Type}"
                    ),
                    cancellationToken
                );
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Failed to bridge notification {NotificationId} to Web Push for user {UserId}.",
                    entity.Id,
                    input.UserId
                );
            }
        }

        return true;
    }

    private static bool IsTypeEnabled(UserNotificationPreference? prefs, NotificationType type)
    {
        if (prefs is null)
        {
            return true;
        }

        return type switch
        {
            NotificationType.General => prefs.NotifyOnGeneral,
            NotificationType.System => prefs.NotifyOnSystem,
            NotificationType.TaskActivity => prefs.NotifyOnTaskActivity,
            NotificationType.Security => prefs.NotifyOnSecurity,
            _ => true,
        };
    }

    internal static bool IsWithinQuietHours(
        UserNotificationPreference? prefs,
        DateTimeOffset utcNow
    )
    {
        if (prefs?.QuietHoursStartUtc is not int start || prefs.QuietHoursEndUtc is not int end)
        {
            return false;
        }

        var hour = utcNow.UtcDateTime.Hour;
        if (start < end)
        {
            return hour >= start && hour < end;
        }

        if (start > end)
        {
            return hour >= start || hour < end;
        }

        return false;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static UserNotificationPreferenceDto MapPreferences(UserNotificationPreference p) =>
        new(
            p.NotifyOnGeneral,
            p.NotifyOnSystem,
            p.NotifyOnTaskActivity,
            p.NotifyOnSecurity,
            p.EnableWebPush,
            p.QuietHoursStartUtc,
            p.QuietHoursEndUtc,
            p.TimeZoneId
        );
}
