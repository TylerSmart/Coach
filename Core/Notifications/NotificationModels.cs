using System.ComponentModel.DataAnnotations;

namespace App.Core.Notifications;

public enum NotificationType
{
    General = 0,
    System = 1,
    TaskActivity = 2,
    Security = 3,
}

public sealed record UserNotificationDto(
    Guid Id,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl,
    bool IsRead,
    DateTimeOffset? ReadAt,
    DateTimeOffset CreatedAt
);

public sealed record NotificationFeedDto(int UnreadCount, IReadOnlyList<UserNotificationDto> Items);

public sealed record UserNotificationPreferenceDto(
    bool NotifyOnGeneral,
    bool NotifyOnSystem,
    bool NotifyOnTaskActivity,
    bool NotifyOnSecurity,
    bool EnableWebPush,
    int? QuietHoursStartUtc,
    int? QuietHoursEndUtc,
    string? TimeZoneId = null
);

public sealed record UpdateNotificationPreferencesRequest(
    bool NotifyOnGeneral = true,
    bool NotifyOnSystem = true,
    bool NotifyOnTaskActivity = true,
    bool NotifyOnSecurity = true,
    bool EnableWebPush = true,
    [Range(0, 23)] int? QuietHoursStartUtc = null,
    [Range(0, 23)] int? QuietHoursEndUtc = null,
    [MaxLength(100)] string? TimeZoneId = null
);

public sealed record SyncTimeZoneRequest([Required, MaxLength(100)] string TimeZoneId);

public sealed record CreateNotificationInput(
    Guid UserId,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true
);

public sealed record BroadcastNotificationInput(
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true
);
