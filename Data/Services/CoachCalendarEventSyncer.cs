using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public interface ICoachCalendarEventSyncer
{
    /// <summary>
    /// Pushes updated titles, notes, or times for already-linked scheduled blocks
    /// to the dedicated "Coach" Google Calendar.
    /// </summary>
    Task SyncBlocksAsync(
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Deletes events on the dedicated "Coach" Google Calendar for removed or paused scheduled blocks.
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
            var remindersByBlockId = await BlockCalendarReminderLoader.ResolveForBlocksAsync(
                dbContext,
                userId,
                syncedBlocks,
                cancellationToken
            );
            foreach (var block in syncedBlocks)
            {
                try
                {
                    var reminder = remindersByBlockId.GetValueOrDefault(
                        block.Id,
                        GoogleCalendarEventReminder.CalendarDefault
                    );
                    var eventId = await googleClient.UpsertCoachEventAsync(
                        accessToken,
                        conn.CoachCalendarId,
                        new GoogleCalendarEventInput(
                            block.ExternalGoogleEventId,
                            block.Title,
                            block.Notes ?? "Scheduled by Coach",
                            block.StartUtc,
                            block.EndUtc,
                            reminder
                        ),
                        cancellationToken
                    );
                    block.ExternalGoogleEventId = eventId;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(
                        ex,
                        "Failed syncing renamed block {BlockId} to Google Calendar for user {UserId}",
                        block.Id,
                        userId
                    );
                    conn.LastError = $"Google event rename sync warning: {ex.Message}";
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Failed refreshing Google access token while syncing renamed blocks for user {UserId}",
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

        var eventIds = blocks
            .Where(b => !string.IsNullOrWhiteSpace(b.ExternalGoogleEventId))
            .Select(b => b.ExternalGoogleEventId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (eventIds.Count == 0)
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
            foreach (var eventId in eventIds)
            {
                try
                {
                    await googleClient.DeleteCoachEventAsync(
                        accessToken,
                        conn.CoachCalendarId,
                        eventId,
                        cancellationToken
                    );
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(
                        ex,
                        "Failed deleting Google Coach event {EventId} for user {UserId}",
                        eventId,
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
}
