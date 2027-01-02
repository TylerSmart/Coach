using System.Text.Json;
using App.Core.Exceptions;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public interface ICoachCalendarEventSyncer
{
    /// <summary>
    /// Validates and resolves a user's requested custom secondary Google Calendar ID.
    /// Returns (null, null) when blank or equal to the user's default Coach calendar.
    /// </summary>
    Task<(string? CalendarId, string? CalendarName)> ValidateAndResolveTargetCalendarAsync(
        Guid userId,
        string? requestedCalendarId,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Validates and resolves a user's requested custom secondary Google Calendar ID.
    /// Returns (null, null) when blank, or when equal to the user's default Coach calendar
    /// unless <paramref name="allowExplicitDefaultCoachCalendar"/> is true (for habit-level overrides).
    /// </summary>
    Task<(string? CalendarId, string? CalendarName)> ValidateAndResolveTargetCalendarAsync(
        Guid userId,
        string? requestedCalendarId,
        bool allowExplicitDefaultCoachCalendar,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Pushes updated titles, notes, times, or target-calendar migrations for already-linked scheduled blocks.
    /// </summary>
    Task SyncBlocksAsync(
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Deletes events on their respective secondary Google Calendars for removed or paused scheduled blocks.
    /// </summary>
    Task DeleteBlocksAsync(
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    );
}

public sealed class CoachCalendarEventSyncer(
    AppDbContext dbContext,
    IGoogleCalendarClient googleClient,
    ICalendarSecretProtector secretProtector,
    ILogger<CoachCalendarEventSyncer> logger
) : ICoachCalendarEventSyncer
{
    public Task<(string? CalendarId, string? CalendarName)> ValidateAndResolveTargetCalendarAsync(
        Guid userId,
        string? requestedCalendarId,
        CancellationToken cancellationToken = default
    ) =>
        ValidateAndResolveTargetCalendarAsync(
            userId,
            requestedCalendarId,
            allowExplicitDefaultCoachCalendar: false,
            cancellationToken
        );

    public async Task<(
        string? CalendarId,
        string? CalendarName
    )> ValidateAndResolveTargetCalendarAsync(
        Guid userId,
        string? requestedCalendarId,
        bool allowExplicitDefaultCoachCalendar,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(requestedCalendarId))
        {
            return (null, null);
        }

        var candidateId = requestedCalendarId.Trim();
        if (string.Equals(candidateId, "primary", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                "Coach cannot write events to your primary Google Calendar. Select the dedicated Coach calendar or another writable secondary calendar.",
                "Primary calendar not allowed"
            );
        }

        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (conn is null || string.IsNullOrWhiteSpace(conn.EncryptedAccessToken))
        {
            throw new DomainValidationException(
                "Connect Google Calendar before assigning a custom destination calendar.",
                "Google Calendar not connected"
            );
        }

        if (
            !string.IsNullOrWhiteSpace(conn.AccountEmail)
            && string.Equals(
                candidateId,
                conn.AccountEmail.Trim(),
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            throw new DomainValidationException(
                "Coach cannot write events to your primary Google Calendar. Select the dedicated Coach calendar or another writable secondary calendar.",
                "Primary calendar not allowed"
            );
        }

        if (
            !string.IsNullOrWhiteSpace(conn.CoachCalendarId)
            && string.Equals(candidateId, conn.CoachCalendarId, StringComparison.Ordinal)
        )
        {
            return allowExplicitDefaultCoachCalendar
                ? (conn.CoachCalendarId, conn.CoachCalendarName)
                : (null, null);
        }

        var available = DeserializeCalendars(conn.AvailableCalendarsJson);
        var match = available.FirstOrDefault(c =>
            string.Equals(c.Id, candidateId, StringComparison.Ordinal)
        );

        if (match is null)
        {
            var accessToken = await EnsureValidAccessTokenAsync(conn, cancellationToken);
            var refreshedCalendars = await googleClient.ListCalendarsAsync(
                accessToken,
                cancellationToken
            );
            var marked = refreshedCalendars
                .Select(c =>
                    c with
                    {
                        IsCoachCalendar = string.Equals(
                            c.Id,
                            conn.CoachCalendarId,
                            StringComparison.Ordinal
                        ),
                    }
                )
                .ToList();
            conn.AvailableCalendarsJson = JsonSerializer.Serialize(marked);
            await dbContext.SaveChangesAsync(cancellationToken);

            match = marked.FirstOrDefault(c =>
                string.Equals(c.Id, candidateId, StringComparison.Ordinal)
            );
        }

        if (match is null)
        {
            throw new DomainValidationException(
                "The selected Google Calendar could not be found in your connected account.",
                "Calendar not found"
            );
        }

        if (match.IsPrimary)
        {
            throw new DomainValidationException(
                "Coach cannot write events to your primary Google Calendar. Select the dedicated Coach calendar or another writable secondary calendar.",
                "Primary calendar not allowed"
            );
        }

        if (match.IsCoachCalendar)
        {
            return allowExplicitDefaultCoachCalendar ? (match.Id, match.Summary) : (null, null);
        }

        if (
            !string.Equals(match.AccessRole, "owner", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(match.AccessRole, "writer", StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new DomainValidationException(
                $"The calendar '{match.Summary}' is read-only ({match.AccessRole ?? "reader"}). Coach can only write events to calendars where you have owner or writer access.",
                "Read-only calendar"
            );
        }

        var summary = match.Summary.Trim();
        if (summary.Length > 120)
        {
            summary = summary[..120];
        }

        return (match.Id, summary);
    }

    public async Task SyncBlocksAsync(
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    )
    {
        if (blocks.Count == 0)
        {
            return;
        }

        var syncedBlocks = blocks
            .Where(b =>
                !string.IsNullOrWhiteSpace(b.ExternalGoogleEventId)
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToList();
        if (syncedBlocks.Count == 0)
        {
            return;
        }

        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (
            conn is null
            || string.IsNullOrWhiteSpace(conn.CoachCalendarId)
            || string.IsNullOrWhiteSpace(conn.EncryptedAccessToken)
        )
        {
            return;
        }

        try
        {
            var accessToken = await EnsureValidAccessTokenAsync(conn, cancellationToken);
            var specsByBlockId = await BlockCalendarReminderLoader.ResolveSyncSpecsForBlocksAsync(
                dbContext,
                userId,
                conn,
                syncedBlocks,
                cancellationToken
            );
            foreach (var block in syncedBlocks)
            {
                try
                {
                    var spec = specsByBlockId.GetValueOrDefault(
                        block.Id,
                        new BlockGoogleSyncSpec(
                            GoogleCalendarEventReminder.CalendarDefault,
                            conn.CoachCalendarId
                        )
                    );
                    var currentCalId = !string.IsNullOrWhiteSpace(block.ExternalGoogleCalendarId)
                        ? block.ExternalGoogleCalendarId
                        : conn.CoachCalendarId;

                    if (
                        !string.Equals(
                            currentCalId,
                            spec.TargetCalendarId,
                            StringComparison.Ordinal
                        )
                    )
                    {
                        var oldEventId = block.ExternalGoogleEventId!;
                        var newEventId = await googleClient.UpsertCoachEventAsync(
                            accessToken,
                            spec.TargetCalendarId,
                            new GoogleCalendarEventInput(
                                ExistingEventId: null,
                                block.Title,
                                block.Notes ?? "Scheduled by Coach",
                                block.StartUtc,
                                block.EndUtc,
                                spec.Reminder
                            ),
                            cancellationToken
                        );
                        block.ExternalGoogleEventId = newEventId;
                        block.ExternalGoogleCalendarId = spec.TargetCalendarId;

                        try
                        {
                            await googleClient.DeleteCoachEventAsync(
                                accessToken,
                                currentCalId,
                                oldEventId,
                                cancellationToken
                            );
                        }
                        catch (Exception cleanupEx)
                            when (cleanupEx is not OperationCanceledException)
                        {
                            logger.LogWarning(
                                cleanupEx,
                                "Failed deleting old Google event {EventId} from calendar {CalendarId} after migrating block {BlockId} for user {UserId}",
                                oldEventId,
                                currentCalId,
                                block.Id,
                                userId
                            );
                        }
                    }
                    else
                    {
                        var eventId = await googleClient.UpsertCoachEventAsync(
                            accessToken,
                            spec.TargetCalendarId,
                            new GoogleCalendarEventInput(
                                block.ExternalGoogleEventId,
                                block.Title,
                                block.Notes ?? "Scheduled by Coach",
                                block.StartUtc,
                                block.EndUtc,
                                spec.Reminder
                            ),
                            cancellationToken
                        );
                        block.ExternalGoogleEventId = eventId;
                        block.ExternalGoogleCalendarId = spec.TargetCalendarId;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(
                        ex,
                        "Failed syncing block {BlockId} to Google Calendar for user {UserId}",
                        block.Id,
                        userId
                    );
                    conn.LastError = $"Google event sync warning: {ex.Message}";
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Failed refreshing Google access token while syncing blocks for user {UserId}",
                userId
            );
            conn.LastError = $"Google token refresh warning: {ex.Message}";
        }
    }

    public async Task DeleteBlocksAsync(
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    )
    {
        if (blocks.Count == 0)
        {
            return;
        }

        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (
            conn is null
            || string.IsNullOrWhiteSpace(conn.CoachCalendarId)
            || string.IsNullOrWhiteSpace(conn.EncryptedAccessToken)
        )
        {
            return;
        }

        var targets = blocks
            .Where(b => !string.IsNullOrWhiteSpace(b.ExternalGoogleEventId))
            .Select(b =>
                (
                    CalendarId: !string.IsNullOrWhiteSpace(b.ExternalGoogleCalendarId)
                        ? b.ExternalGoogleCalendarId!
                        : conn.CoachCalendarId!,
                    EventId: b.ExternalGoogleEventId!
                )
            )
            .Distinct()
            .ToList();
        if (targets.Count == 0)
        {
            return;
        }

        try
        {
            var accessToken = await EnsureValidAccessTokenAsync(conn, cancellationToken);
            foreach (var (calendarId, eventId) in targets)
            {
                try
                {
                    await googleClient.DeleteCoachEventAsync(
                        accessToken,
                        calendarId,
                        eventId,
                        cancellationToken
                    );
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(
                        ex,
                        "Failed deleting Google event {EventId} from calendar {CalendarId} for user {UserId}",
                        eventId,
                        calendarId,
                        userId
                    );
                    conn.LastError = $"Google event cleanup warning: {ex.Message}";
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Failed refreshing Google access token while deleting blocks for user {UserId}",
                userId
            );
            conn.LastError = $"Google token refresh warning: {ex.Message}";
        }
    }

    private async Task<string> EnsureValidAccessTokenAsync(
        CalendarConnection conn,
        CancellationToken cancellationToken
    )
    {
        var currentAccess = secretProtector.Unprotect(conn.EncryptedAccessToken!);
        if (
            conn.TokenExpiresAtUtc.HasValue
            && conn.TokenExpiresAtUtc.Value <= DateTimeOffset.UtcNow.AddMinutes(5)
            && !string.IsNullOrWhiteSpace(conn.EncryptedRefreshToken)
        )
        {
            var refresh = secretProtector.Unprotect(conn.EncryptedRefreshToken);
            var refreshed = await googleClient.RefreshAccessTokenAsync(refresh, cancellationToken);
            conn.EncryptedAccessToken = secretProtector.Protect(refreshed.AccessToken);
            if (!string.IsNullOrWhiteSpace(refreshed.RefreshToken))
            {
                conn.EncryptedRefreshToken = secretProtector.Protect(refreshed.RefreshToken);
            }
            conn.TokenExpiresAtUtc = refreshed.ExpiresAtUtc;
            return refreshed.AccessToken;
        }

        return currentAccess;
    }

    private static List<GoogleCalendarListItemDto> DeserializeCalendars(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<GoogleCalendarListItemDto>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
