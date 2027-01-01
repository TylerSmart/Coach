using System.ComponentModel.DataAnnotations;

namespace App.Core.Scheduling;

public static class CalendarSourceKey
{
    public static string ForGoogle(string externalCalendarId) =>
        $"google:{externalCalendarId.Trim()}";

    public static string ForIcs(Guid icsSubscriptionId) => $"ics:{icsSubscriptionId:D}";

    public static string ForEvent(
        string sourceType,
        string externalCalendarId,
        Guid? icsSubscriptionId
    ) =>
        icsSubscriptionId.HasValue ? ForIcs(icsSubscriptionId.Value)
        : string.Equals(sourceType, "Ics", StringComparison.OrdinalIgnoreCase)
            ? $"ics:{externalCalendarId.Trim()}"
        : ForGoogle(externalCalendarId);

    public static string ForEventInstance(
        string sourceType,
        string externalCalendarId,
        Guid? icsSubscriptionId,
        string? externalEventId,
        string? fallbackTitle = null,
        DateTimeOffset? fallbackStartUtc = null
    )
    {
        var sourceKey = ForEvent(sourceType, externalCalendarId, icsSubscriptionId);
        if (!string.IsNullOrWhiteSpace(externalEventId))
        {
            return $"{sourceKey}::{externalEventId.Trim()}";
        }

        var safeTitle = string.IsNullOrWhiteSpace(fallbackTitle) ? "Busy" : fallbackTitle.Trim();
        var startStamp = fallbackStartUtc?.ToUnixTimeSeconds() ?? 0;
        return $"{sourceKey}::fallback:{safeTitle}::{startStamp}";
    }
}

public sealed record GoogleCalendarListItemDto(
    string Id,
    string Summary,
    string? BackgroundColor,
    bool IsPrimary,
    bool IsCoachCalendar,
    string? AccessRole
);

public sealed record AvailableCalendarSourceDto(
    string Key,
    string Label,
    string SourceType,
    bool IsDefaultConflictSource,
    bool IsPrimary
);

public sealed record CalendarConnectionDto(
    Guid? Id,
    CalendarProvider Provider,
    bool IsConfiguredOnServer,
    bool IsConnected,
    string? AccountEmail,
    string? CoachCalendarId,
    string? CoachCalendarName,
    IReadOnlyList<string> SelectedReadCalendarIds,
    IReadOnlyList<GoogleCalendarListItemDto> AvailableCalendars,
    DateTimeOffset? LastSyncedAtUtc,
    string? LastError,
    IReadOnlyList<string>? GoalOnlyCalendarIds = null
);

public sealed record GoogleOAuthStartResponse(
    bool IsConfigured,
    string? AuthorizationUrl,
    string? Message
);

public sealed record UpdateSelectedCalendarsRequest(
    [Required] IReadOnlyList<string> SelectedReadCalendarIds,
    IReadOnlyList<string>? GoalOnlyCalendarIds = null
);

public sealed record CreateCustomGoogleCalendarRequest(
    [Required, MaxLength(120)] string Summary,
    [MaxLength(500)] string? Description = null,
    [MaxLength(256)] string? ShareWithEmail = null,
    [MaxLength(20)] string ShareRole = "writer",
    bool IncludeInGoalOnlyConflicts = true
);

public sealed record CreatedGoogleCalendarDto(
    GoogleCalendarListItemDto Calendar,
    bool WasShared,
    string? SharedWithEmail,
    string? ShareWarning
);

public sealed record IcsSubscriptionDto(
    Guid Id,
    string Name,
    string MaskedUrl,
    string ColorToken,
    bool IsEnabled,
    DateTimeOffset? LastSyncedAtUtc,
    string? LastError,
    int EventCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    bool IncludeInDefaultConflicts = true
);

public sealed record CreateIcsSubscriptionRequest(
    [Required, MaxLength(120)] string Name,
    [Required, MaxLength(2048)] string Url,
    [MaxLength(40)] string ColorToken = "secondary",
    bool IncludeInDefaultConflicts = true
);

public sealed record UpdateIcsSubscriptionRequest(
    [Required, MaxLength(120)] string Name,
    [MaxLength(2048)] string? Url,
    [MaxLength(40)] string ColorToken = "secondary",
    bool IsEnabled = true,
    bool IncludeInDefaultConflicts = true
);

public sealed record ExternalCalendarEventDto(
    Guid Id,
    string SourceType,
    string SourceLabel,
    string ExternalCalendarId,
    string Title,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    bool IsAllDay,
    ExternalEventBusyState BusyState,
    bool IsCoachOwned,
    string? CalendarSourceKey = null,
    bool IsGoalOnlySource = false
);

public sealed record CalendarSyncResultDto(
    int SyncedGoogleEvents,
    int SyncedIcsEvents,
    int ConflictsDetected,
    IReadOnlyList<string> Warnings,
    DateTimeOffset SyncedAtUtc,
    int BlocksUpdatedFromGoogle = 0,
    int BlocksRemovedFromGoogle = 0
);

public interface ICalendarSecretProtector
{
    string Protect(string plaintext);

    string Unprotect(string ciphertext);
}

public sealed record GoogleTokenSet(
    string AccessToken,
    string? RefreshToken,
    DateTimeOffset? ExpiresAtUtc,
    string? AccountEmail
);

public sealed record GoogleCalendarEventReminder(bool UseDefault, int? PopupMinutesBefore = null)
{
    public static GoogleCalendarEventReminder CalendarDefault { get; } = new(true, null);

    public static GoogleCalendarEventReminder Disabled { get; } = new(false, null);

    public static GoogleCalendarEventReminder Popup(int minutesBefore) =>
        new(
            false,
            Math.Clamp(
                minutesBefore,
                CalendarReminderResolver.MinReminderMinutes,
                CalendarReminderResolver.MaxReminderMinutes
            )
        );
}

public sealed record GoogleCalendarEventInput(
    string? ExistingEventId,
    string Summary,
    string? Description,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    GoogleCalendarEventReminder? Reminder = null
);

public sealed record GoogleExternalEventItem(
    string ExternalEventId,
    string CalendarId,
    string Summary,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    bool IsAllDay,
    ExternalEventBusyState BusyState
);

public interface IGoogleCalendarClient
{
    string BuildAuthorizationUrl(string redirectUri, string stateToken);

    Task<GoogleTokenSet> ExchangeCodeAsync(
        string code,
        string redirectUri,
        CancellationToken cancellationToken = default
    );

    Task<GoogleTokenSet> RefreshAccessTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<GoogleCalendarListItemDto>> ListCalendarsAsync(
        string accessToken,
        CancellationToken cancellationToken = default
    );

    Task<GoogleCalendarListItemDto> EnsureCoachCalendarAsync(
        string accessToken,
        string? existingCoachCalendarId,
        string timeZoneId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<GoogleExternalEventItem>> ListEventsAsync(
        string accessToken,
        string calendarId,
        DateTimeOffset timeMinUtc,
        DateTimeOffset timeMaxUtc,
        TimeZoneInfo? userTimeZone = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Creates a new secondary Google Calendar owned by the authenticated user.
    /// </summary>
    Task<GoogleCalendarListItemDto> CreateSecondaryCalendarAsync(
        string accessToken,
        string summary,
        string? description,
        string timeZoneId,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Shares a writable secondary Google Calendar with a user email via ACL.
    /// </summary>
    Task ShareCalendarWithUserAsync(
        string accessToken,
        string calendarId,
        string userEmail,
        string role = "writer",
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Fetches a single event strictly inside a writable secondary Google Calendar.
    /// Returns null when the event was deleted or cancelled in Google Calendar (HTTP 404/410 or status=cancelled).
    /// </summary>
    Task<GoogleExternalEventItem?> GetCoachEventAsync(
        string accessToken,
        string coachCalendarId,
        string externalEventId,
        TimeZoneInfo? userTimeZone = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Creates or updates an event strictly inside a writable secondary Google Calendar.
    /// </summary>
    Task<string> UpsertCoachEventAsync(
        string accessToken,
        string coachCalendarId,
        GoogleCalendarEventInput input,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Deletes an event strictly inside a writable secondary Google Calendar.
    /// </summary>
    Task DeleteCoachEventAsync(
        string accessToken,
        string coachCalendarId,
        string externalEventId,
        CancellationToken cancellationToken = default
    );
}

public interface IIcsFeedClient
{
    Task<string> FetchIcsAsync(string feedUrl, CancellationToken cancellationToken = default);
}

public interface ICalendarIntegrationService
{
    Task<CalendarConnectionDto> GetStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<GoogleOAuthStartResponse> StartGoogleOAuthAsync(
        Guid userId,
        string callbackUri,
        CancellationToken cancellationToken = default
    );

    Task<CalendarConnectionDto> CompleteGoogleOAuthAsync(
        string state,
        string code,
        string callbackUri,
        CancellationToken cancellationToken = default
    );

    Task<CalendarConnectionDto> UpdateSelectedCalendarsAsync(
        Guid userId,
        UpdateSelectedCalendarsRequest request,
        CancellationToken cancellationToken = default
    );

    Task DisconnectGoogleAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IcsSubscriptionDto>> GetIcsSubscriptionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<IcsSubscriptionDto> CreateIcsSubscriptionAsync(
        Guid userId,
        CreateIcsSubscriptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IcsSubscriptionDto?> UpdateIcsSubscriptionAsync(
        Guid userId,
        Guid id,
        UpdateIcsSubscriptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteIcsSubscriptionAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<CalendarSyncResultDto> SyncUserCalendarsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<Guid>> GetActiveSyncUserIdsAsync(
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AvailableCalendarSourceDto>> GetAvailableConflictSourcesAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<GoogleCalendarListItemDto>> GetWritableGoogleCalendarsAsync(
        Guid userId,
        bool refresh = false,
        CancellationToken cancellationToken = default
    );

    Task<CreatedGoogleCalendarDto> CreateCustomGoogleCalendarAsync(
        Guid userId,
        CreateCustomGoogleCalendarRequest request,
        CancellationToken cancellationToken = default
    );
}
