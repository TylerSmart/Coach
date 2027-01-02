using System.Net.Mail;
using System.Text.Json;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace App.Data.Services;

public sealed class CalendarIntegrationService(
    AppDbContext dbContext,
    IGoogleCalendarClient googleClient,
    IIcsFeedClient icsClient,
    ICalendarSecretProtector secretProtector,
    ICoachPreferencesService preferencesService,
    IScheduleService scheduleService,
    ICoachRealtimeNotifier realtimeNotifier,
    IOptions<GoogleCalendarOptions> options,
    ILogger<CalendarIntegrationService> logger
) : ICalendarIntegrationService
{
    private sealed record OAuthStatePayload(Guid UserId, DateTimeOffset ExpiresAtUtc, string Nonce);

    public async Task<CalendarConnectionDto> GetStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var conn = await dbContext
            .CalendarConnections.AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.UserId == userId && c.Provider == CalendarProvider.Google,
                cancellationToken
            );

        if (conn is null)
        {
            return new CalendarConnectionDto(
                null,
                CalendarProvider.Google,
                options.Value.IsConfigured,
                false,
                null,
                null,
                "Coach",
                [],
                [],
                null,
                null,
                []
            );
        }

        return MapConnectionDto(conn, options.Value.IsConfigured);
    }

    public Task<GoogleOAuthStartResponse> StartGoogleOAuthAsync(
        Guid userId,
        string callbackUri,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!options.Value.IsConfigured)
        {
            return Task.FromResult(
                new GoogleOAuthStartResponse(
                    false,
                    null,
                    "Google Calendar OAuth credentials are not configured on this Coach instance."
                )
            );
        }

        var effectiveCallback = ResolveCallbackUri(callbackUri);
        var stateJson = JsonSerializer.Serialize(
            new OAuthStatePayload(
                userId,
                DateTimeOffset.UtcNow.AddMinutes(15),
                Guid.NewGuid().ToString("N")
            )
        );
        var protectedState = secretProtector.Protect(stateJson);
        var authUrl = googleClient.BuildAuthorizationUrl(effectiveCallback, protectedState);

        return Task.FromResult(new GoogleOAuthStartResponse(true, authUrl, null));
    }

    public async Task<CalendarConnectionDto> CompleteGoogleOAuthAsync(
        string state,
        string code,
        string callbackUri,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(code))
        {
            throw new DomainValidationException(
                "Missing Google OAuth authorization code or state.",
                "Invalid Google callback"
            );
        }

        OAuthStatePayload? payload;
        try
        {
            var rawJson = secretProtector.Unprotect(state);
            payload = JsonSerializer.Deserialize<OAuthStatePayload>(rawJson);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DomainValidationException(
                "Google OAuth state token could not be verified.",
                "Invalid OAuth state"
            );
        }

        if (payload is null || payload.ExpiresAtUtc < DateTimeOffset.UtcNow)
        {
            throw new DomainValidationException(
                "Google OAuth sign-in session expired. Please try connecting again.",
                "Expired OAuth state"
            );
        }

        var effectiveCallback = ResolveCallbackUri(callbackUri);
        var tokens = await googleClient.ExchangeCodeAsync(
            code,
            effectiveCallback,
            cancellationToken
        );

        var prefs = await preferencesService.GetAsync(payload.UserId, cancellationToken);
        var existing = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == payload.UserId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );

        var coachCal = await googleClient.EnsureCoachCalendarAsync(
            tokens.AccessToken,
            existing?.CoachCalendarId,
            prefs.TimeZoneId,
            cancellationToken
        );

        var available = await googleClient.ListCalendarsAsync(
            tokens.AccessToken,
            cancellationToken
        );
        var markedAvailable = available
            .Select(c =>
                c with
                {
                    IsCoachCalendar = string.Equals(c.Id, coachCal.Id, StringComparison.Ordinal),
                }
            )
            .ToList();

        if (!markedAvailable.Any(c => c.IsCoachCalendar))
        {
            markedAvailable.Add(coachCal with { IsCoachCalendar = true });
        }

        if (existing is null)
        {
            var defaultSelected = markedAvailable
                .Where(c => c.IsPrimary && !c.IsCoachCalendar)
                .Select(c => c.Id)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            existing = new CalendarConnection
            {
                Id = Guid.NewGuid(),
                UserId = payload.UserId,
                Provider = CalendarProvider.Google,
                AccountEmail = tokens.AccountEmail,
                EncryptedAccessToken = secretProtector.Protect(tokens.AccessToken),
                EncryptedRefreshToken = string.IsNullOrWhiteSpace(tokens.RefreshToken)
                    ? null
                    : secretProtector.Protect(tokens.RefreshToken),
                TokenExpiresAtUtc = tokens.ExpiresAtUtc,
                CoachCalendarId = coachCal.Id,
                CoachCalendarName = coachCal.Summary,
                SelectedReadCalendarIdsJson = JsonSerializer.Serialize(defaultSelected),
                AvailableCalendarsJson = JsonSerializer.Serialize(markedAvailable),
                LastError = null,
            };
            dbContext.CalendarConnections.Add(existing);
        }
        else
        {
            existing.AccountEmail = tokens.AccountEmail ?? existing.AccountEmail;
            existing.EncryptedAccessToken = secretProtector.Protect(tokens.AccessToken);
            if (!string.IsNullOrWhiteSpace(tokens.RefreshToken))
            {
                existing.EncryptedRefreshToken = secretProtector.Protect(tokens.RefreshToken);
            }
            existing.TokenExpiresAtUtc = tokens.ExpiresAtUtc;
            existing.CoachCalendarId = coachCal.Id;
            existing.CoachCalendarName = coachCal.Summary;
            existing.AvailableCalendarsJson = JsonSerializer.Serialize(markedAvailable);
            existing.LastError = null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await SyncUserCalendarsAsync(payload.UserId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(
                ex,
                "Initial Google Calendar sync failed after OAuth completion for user {UserId}.",
                payload.UserId
            );
            existing.LastError = ex.Message;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return MapConnectionDto(existing, options.Value.IsConfigured);
    }

    public async Task<CalendarConnectionDto> UpdateSelectedCalendarsAsync(
        Guid userId,
        UpdateSelectedCalendarsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (conn is null)
        {
            throw new NotFoundException("No Google Calendar connection found for your account.");
        }

        var selected = request
            .SelectedReadCalendarIds.Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Where(id => !string.Equals(id, conn.CoachCalendarId, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var selectedSet = selected.ToHashSet(StringComparer.Ordinal);
        var goalOnly = request.GoalOnlyCalendarIds is not null
            ? request
                .GoalOnlyCalendarIds.Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Where(selectedSet.Contains)
                .Distinct(StringComparer.Ordinal)
                .ToList()
            : DeserializeList(conn.GoalOnlyCalendarIdsJson)
                .Where(selectedSet.Contains)
                .Distinct(StringComparer.Ordinal)
                .ToList();

        conn.SelectedReadCalendarIdsJson = JsonSerializer.Serialize(selected);
        conn.GoalOnlyCalendarIdsJson = JsonSerializer.Serialize(goalOnly);
        await dbContext.SaveChangesAsync(cancellationToken);

        await SyncUserCalendarsAsync(userId, cancellationToken);
        return MapConnectionDto(conn, options.Value.IsConfigured);
    }

    public async Task DisconnectGoogleAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (conn is null)
        {
            return;
        }

        var events = await dbContext
            .ExternalCalendarEvents.Where(e => e.CalendarConnectionId == conn.Id)
            .ToListAsync(cancellationToken);
        if (events.Count > 0)
        {
            dbContext.ExternalCalendarEvents.RemoveRange(events);
        }

        var syncedBlocks = await dbContext
            .ScheduledBlocks.Where(b => b.UserId == userId && b.ExternalGoogleEventId != null)
            .ToListAsync(cancellationToken);
        foreach (var block in syncedBlocks)
        {
            block.ExternalGoogleEventId = null;
            block.ExternalGoogleCalendarId = null;
            if (block.Status == ScheduledBlockStatus.Synced)
            {
                block.Status = ScheduledBlockStatus.Confirmed;
            }
        }

        dbContext.CalendarConnections.Remove(conn);
        await dbContext.SaveChangesAsync(cancellationToken);
        await scheduleService.RecalculateConflictsAsync(
            userId,
            notifyUser: false,
            cancellationToken
        );
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { Disconnected = true },
            cancellationToken
        );
    }

    public async Task<IReadOnlyList<IcsSubscriptionDto>> GetIcsSubscriptionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var subs = await dbContext
            .IcsSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);

        var counts = await dbContext
            .ExternalCalendarEvents.AsNoTracking()
            .Where(e => e.UserId == userId && e.IcsSubscriptionId != null)
            .GroupBy(e => e.IcsSubscriptionId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);

        return subs.Select(s => MapIcsDto(s, counts.GetValueOrDefault(s.Id))).ToList();
    }

    public async Task<IcsSubscriptionDto> CreateIcsSubscriptionAsync(
        Guid userId,
        CreateIcsSubscriptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException(
                "Feed name is required.",
                "Invalid ICS subscription"
            );
        }

        var validatedUri = CalendarUrlValidator.ValidateSyntax(
            request.Url,
            options.Value.AllowPrivateNetworkIcs
        );
        var normalizedUrl = validatedUri.ToString();

        var entity = new IcsSubscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            EncryptedUrl = secretProtector.Protect(normalizedUrl),
            UrlHostPreview = CalendarUrlValidator.MaskUrl(normalizedUrl),
            ColorToken = string.IsNullOrWhiteSpace(request.ColorToken)
                ? "secondary"
                : request.ColorToken.Trim(),
            IsEnabled = true,
            IncludeInDefaultConflicts = request.IncludeInDefaultConflicts,
        };

        dbContext.IcsSubscriptions.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return MapIcsDto(entity, 0);
    }

    public async Task<IcsSubscriptionDto?> UpdateIcsSubscriptionAsync(
        Guid userId,
        Guid id,
        UpdateIcsSubscriptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext.IcsSubscriptions.FirstOrDefaultAsync(
            s => s.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to update this calendar feed."
            );
        }

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException(
                "Feed name is required.",
                "Invalid ICS subscription"
            );
        }

        var wasEnabled = entity.IsEnabled;
        var wasDefault = entity.IncludeInDefaultConflicts;

        entity.Name = name;
        entity.ColorToken = string.IsNullOrWhiteSpace(request.ColorToken)
            ? entity.ColorToken
            : request.ColorToken.Trim();
        entity.IsEnabled = request.IsEnabled;
        entity.IncludeInDefaultConflicts = request.IncludeInDefaultConflicts;

        if (!string.IsNullOrWhiteSpace(request.Url))
        {
            var validatedUri = CalendarUrlValidator.ValidateSyntax(
                request.Url,
                options.Value.AllowPrivateNetworkIcs
            );
            var normalizedUrl = validatedUri.ToString();
            entity.EncryptedUrl = secretProtector.Protect(normalizedUrl);
            entity.UrlHostPreview = CalendarUrlValidator.MaskUrl(normalizedUrl);
        }

        if (!entity.IsEnabled && wasEnabled)
        {
            var staleEvents = await dbContext
                .ExternalCalendarEvents.Where(e => e.IcsSubscriptionId == id)
                .ToListAsync(cancellationToken);
            if (staleEvents.Count > 0)
            {
                dbContext.ExternalCalendarEvents.RemoveRange(staleEvents);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (wasEnabled != entity.IsEnabled || wasDefault != entity.IncludeInDefaultConflicts)
        {
            await scheduleService.RecalculateConflictsAsync(
                userId,
                notifyUser: false,
                cancellationToken
            );
        }

        var count = await dbContext
            .ExternalCalendarEvents.AsNoTracking()
            .CountAsync(e => e.IcsSubscriptionId == id, cancellationToken);

        return MapIcsDto(entity, count);
    }

    public async Task<bool> DeleteIcsSubscriptionAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.IcsSubscriptions.FirstOrDefaultAsync(
            s => s.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to delete this calendar feed."
            );
        }

        var events = await dbContext
            .ExternalCalendarEvents.Where(e => e.IcsSubscriptionId == id)
            .ToListAsync(cancellationToken);
        if (events.Count > 0)
        {
            dbContext.ExternalCalendarEvents.RemoveRange(events);
        }

        dbContext.IcsSubscriptions.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        await scheduleService.RecalculateConflictsAsync(
            userId,
            notifyUser: false,
            cancellationToken
        );
        return true;
    }

    public async Task<CalendarSyncResultDto> SyncUserCalendarsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);
        var today = await preferencesService.GetUserLocalDateAsync(
            userId,
            DateTimeOffset.UtcNow,
            cancellationToken
        );

        var rangeStartUtc = DeterministicScheduler.LocalToUtc(
            today.AddDays(-2),
            TimeOnly.MinValue,
            userTz
        );
        var rangeEndUtc = DeterministicScheduler.LocalToUtc(
            today.AddDays(15),
            TimeOnly.MinValue,
            userTz
        );

        var now = DateTimeOffset.UtcNow;
        var syncedGoogleCount = 0;
        var syncedIcsCount = 0;
        var blocksUpdatedFromGoogle = 0;
        var blocksRemovedFromGoogle = 0;
        var warnings = new List<string>();

        // 1. Sync Google Calendar
        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (conn is not null && !string.IsNullOrWhiteSpace(conn.EncryptedAccessToken))
        {
            try
            {
                var accessToken = await EnsureValidAccessTokenAsync(conn, cancellationToken);
                var calendars = await googleClient.ListCalendarsAsync(
                    accessToken,
                    cancellationToken
                );
                var calendarMap = calendars.ToDictionary(c => c.Id, c => c, StringComparer.Ordinal);
                var selectedIds = DeserializeList(conn.SelectedReadCalendarIdsJson);
                var selectedReadSet = selectedIds.ToHashSet(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(conn.CoachCalendarId))
                {
                    selectedReadSet.Add(conn.CoachCalendarId);
                }

                var knownBlocks = await dbContext
                    .ScheduledBlocks.Where(b =>
                        b.UserId == userId && b.ExternalGoogleEventId != null
                    )
                    .ToListAsync(cancellationToken);

                string ResolveBlockCalendarId(ScheduledBlock b) =>
                    !string.IsNullOrWhiteSpace(b.ExternalGoogleCalendarId)
                        ? b.ExternalGoogleCalendarId!
                        : (conn.CoachCalendarId ?? string.Empty);

                var knownBlocksByKey = knownBlocks
                    .GroupBy(b =>
                        (CalendarId: ResolveBlockCalendarId(b), EventId: b.ExternalGoogleEventId!)
                    )
                    .ToDictionary(g => g.Key, g => g.First());

                var calendarsToPoll = new HashSet<string>(selectedReadSet, StringComparer.Ordinal);
                foreach (var block in knownBlocks)
                {
                    var blockCalId = ResolveBlockCalendarId(block);
                    if (!string.IsNullOrWhiteSpace(blockCalId))
                    {
                        calendarsToPoll.Add(blockCalId);
                    }
                }

                var seenKnownEventKeys = new HashSet<(string CalendarId, string EventId)>();
                var listedCalendarIds = new HashSet<string>(StringComparer.Ordinal);
                string? blockSyncWarning = null;

                var oldGoogleEvents = await dbContext
                    .ExternalCalendarEvents.Where(e => e.CalendarConnectionId == conn.Id)
                    .ToListAsync(cancellationToken);
                dbContext.ExternalCalendarEvents.RemoveRange(oldGoogleEvents);

                foreach (var calId in calendarsToPoll)
                {
                    var isCoachCal = string.Equals(
                        calId,
                        conn.CoachCalendarId,
                        StringComparison.Ordinal
                    );
                    IReadOnlyList<GoogleExternalEventItem> items;
                    try
                    {
                        items = await googleClient.ListEventsAsync(
                            accessToken,
                            calId,
                            rangeStartUtc,
                            rangeEndUtc,
                            userTz,
                            cancellationToken
                        );
                    }
                    catch (Exception ex) when (!isCoachCal && ex is not OperationCanceledException)
                    {
                        logger.LogError(
                            ex,
                            "Failed syncing Google calendar {CalendarId} for user {UserId}.",
                            calId,
                            userId
                        );
                        var warn = $"Could not sync Google calendar '{calId}': {ex.Message}";
                        blockSyncWarning = warn;
                        warnings.Add(warn);
                        continue;
                    }

                    listedCalendarIds.Add(calId);
                    var label = calendarMap.TryGetValue(calId, out var calInfo)
                        ? calInfo.Summary
                        : (isCoachCal ? conn.CoachCalendarName : "Google");

                    foreach (var item in items)
                    {
                        ScheduledBlock? knownBlock = null;
                        var isCoachOwned = knownBlocksByKey.TryGetValue(
                            (calId, item.ExternalEventId),
                            out knownBlock
                        );

                        if (isCoachOwned && knownBlock is not null)
                        {
                            seenKnownEventKeys.Add((calId, item.ExternalEventId));
                        }

                        var googleSummary = (item.Summary ?? string.Empty).Trim();
                        var eventId = item.ExternalEventId;
                        var eventTitle = string.IsNullOrWhiteSpace(googleSummary)
                            ? "Busy"
                            : googleSummary;

                        if (
                            isCoachOwned
                            && knownBlock is not null
                            && knownBlock.Status != ScheduledBlockStatus.Completed
                            && knownBlock.Status != ScheduledBlockStatus.Skipped
                        )
                        {
                            // Pull moved/resized times BEFORE pushing any stale title back so
                            // UpsertCoachEventAsync preserves Google's updated StartUtc/EndUtc.
                            if (ApplyGoogleTimeChangeIfNeeded(knownBlock, item, userTz))
                            {
                                blocksUpdatedFromGoogle++;
                            }

                            if (
                                !string.Equals(
                                    googleSummary,
                                    knownBlock.Title.Trim(),
                                    StringComparison.Ordinal
                                )
                            )
                            {
                                try
                                {
                                    var remindersByBlockId =
                                        await BlockCalendarReminderLoader.ResolveForBlocksAsync(
                                            dbContext,
                                            userId,
                                            [knownBlock],
                                            cancellationToken
                                        );
                                    var reminder = remindersByBlockId.GetValueOrDefault(
                                        knownBlock.Id,
                                        GoogleCalendarEventReminder.CalendarDefault
                                    );
                                    eventId = await googleClient.UpsertCoachEventAsync(
                                        accessToken,
                                        calId,
                                        new GoogleCalendarEventInput(
                                            knownBlock.ExternalGoogleEventId,
                                            knownBlock.Title,
                                            knownBlock.Notes ?? "Scheduled by Coach",
                                            knownBlock.StartUtc,
                                            knownBlock.EndUtc,
                                            reminder
                                        ),
                                        cancellationToken
                                    );
                                    knownBlock.ExternalGoogleEventId = eventId;
                                    knownBlock.ExternalGoogleCalendarId = calId;
                                    eventTitle = knownBlock.Title.Trim();
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    logger.LogError(
                                        ex,
                                        "Failed updating renamed Coach block {BlockId} on Google Calendar {CalendarId} for user {UserId}.",
                                        knownBlock.Id,
                                        calId,
                                        userId
                                    );
                                    blockSyncWarning =
                                        $"Failed updating renamed Coach block '{knownBlock.Title}' on Google Calendar: {ex.Message}";
                                    warnings.Add(blockSyncWarning);
                                }
                            }
                        }

                        if (!isCoachOwned && !selectedReadSet.Contains(calId))
                        {
                            continue;
                        }

                        dbContext.ExternalCalendarEvents.Add(
                            new ExternalCalendarEvent
                            {
                                Id = Guid.NewGuid(),
                                UserId = userId,
                                CalendarConnectionId = conn.Id,
                                SourceType = "Google",
                                SourceLabel = label,
                                ExternalCalendarId = calId,
                                ExternalEventId = eventId,
                                Title = eventTitle,
                                StartUtc = item.StartUtc,
                                EndUtc = item.EndUtc,
                                IsAllDay = item.IsAllDay,
                                BusyState = item.BusyState,
                                IsCoachOwned = isCoachOwned,
                                LastSyncedAtUtc = now,
                            }
                        );
                        syncedGoogleCount++;
                    }
                }

                var missingInWindowBlocks = knownBlocks
                    .Where(b =>
                    {
                        var bCalId = ResolveBlockCalendarId(b);
                        return !string.IsNullOrWhiteSpace(b.ExternalGoogleEventId)
                            && !string.IsNullOrWhiteSpace(bCalId)
                            && listedCalendarIds.Contains(bCalId)
                            && b.Status != ScheduledBlockStatus.Completed
                            && b.Status != ScheduledBlockStatus.Skipped
                            && b.EndUtc > rangeStartUtc
                            && b.StartUtc < rangeEndUtc
                            && !seenKnownEventKeys.Contains((bCalId, b.ExternalGoogleEventId!));
                    })
                    .ToList();

                foreach (var missingBlock in missingInWindowBlocks)
                {
                    var bCalId = ResolveBlockCalendarId(missingBlock);
                    try
                    {
                        var fetched = await googleClient.GetCoachEventAsync(
                            accessToken,
                            bCalId,
                            missingBlock.ExternalGoogleEventId!,
                            userTz,
                            cancellationToken
                        );

                        if (fetched is null)
                        {
                            missingBlock.ExternalGoogleEventId = null;
                            missingBlock.ExternalGoogleCalendarId = null;
                            missingBlock.Status = ScheduledBlockStatus.Skipped;
                            missingBlock.HasConflict = false;
                            missingBlock.ConflictReason = null;
                            blocksRemovedFromGoogle++;
                            continue;
                        }

                        if (ApplyGoogleTimeChangeIfNeeded(missingBlock, fetched, userTz))
                        {
                            blocksUpdatedFromGoogle++;
                        }

                        var fetchedSummary = (fetched.Summary ?? string.Empty).Trim();
                        if (
                            !string.Equals(
                                fetchedSummary,
                                missingBlock.Title.Trim(),
                                StringComparison.Ordinal
                            )
                        )
                        {
                            var remindersByBlockId =
                                await BlockCalendarReminderLoader.ResolveForBlocksAsync(
                                    dbContext,
                                    userId,
                                    [missingBlock],
                                    cancellationToken
                                );
                            var reminder = remindersByBlockId.GetValueOrDefault(
                                missingBlock.Id,
                                GoogleCalendarEventReminder.CalendarDefault
                            );
                            var updatedEventId = await googleClient.UpsertCoachEventAsync(
                                accessToken,
                                bCalId,
                                new GoogleCalendarEventInput(
                                    missingBlock.ExternalGoogleEventId,
                                    missingBlock.Title,
                                    missingBlock.Notes ?? "Scheduled by Coach",
                                    missingBlock.StartUtc,
                                    missingBlock.EndUtc,
                                    reminder
                                ),
                                cancellationToken
                            );
                            missingBlock.ExternalGoogleEventId = updatedEventId;
                            missingBlock.ExternalGoogleCalendarId = bCalId;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogError(
                            ex,
                            "Failed checking Coach block {BlockId} on Google Calendar {CalendarId} for user {UserId}.",
                            missingBlock.Id,
                            bCalId,
                            userId
                        );
                        blockSyncWarning =
                            $"Failed checking Coach block '{missingBlock.Title}' on Google Calendar: {ex.Message}";
                        warnings.Add(blockSyncWarning);
                    }
                }

                conn.AvailableCalendarsJson = JsonSerializer.Serialize(
                    calendars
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
                        .ToList()
                );
                conn.LastSyncedAtUtc = now;
                conn.LastError = blockSyncWarning;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Google Calendar sync failed for user {UserId}.", userId);
                conn.LastError = ex.Message;
                warnings.Add($"Google Calendar sync warning: {ex.Message}");
            }
        }

        // 2. Sync enabled ICS feeds
        var icsSubs = await dbContext
            .IcsSubscriptions.Where(s => s.UserId == userId && s.IsEnabled)
            .ToListAsync(cancellationToken);

        foreach (var sub in icsSubs)
        {
            try
            {
                var url = secretProtector.Unprotect(sub.EncryptedUrl);
                var rawIcs = await icsClient.FetchIcsAsync(url, cancellationToken);
                var parsedEvents = IcsFeedParser.ParseEvents(
                    rawIcs,
                    rangeStartUtc,
                    rangeEndUtc,
                    userTz
                );

                var oldSubEvents = await dbContext
                    .ExternalCalendarEvents.Where(e => e.IcsSubscriptionId == sub.Id)
                    .ToListAsync(cancellationToken);
                dbContext.ExternalCalendarEvents.RemoveRange(oldSubEvents);

                foreach (var ev in parsedEvents)
                {
                    dbContext.ExternalCalendarEvents.Add(
                        new ExternalCalendarEvent
                        {
                            Id = Guid.NewGuid(),
                            UserId = userId,
                            IcsSubscriptionId = sub.Id,
                            SourceType = "Ics",
                            SourceLabel = sub.Name,
                            ExternalCalendarId = sub.Id.ToString(),
                            ExternalEventId = ev.ExternalEventId,
                            Title = ev.Summary,
                            StartUtc = ev.StartUtc,
                            EndUtc = ev.EndUtc,
                            IsAllDay = ev.IsAllDay,
                            BusyState = ev.BusyState,
                            IsCoachOwned = false,
                            LastSyncedAtUtc = now,
                        }
                    );
                    syncedIcsCount++;
                }

                sub.LastSyncedAtUtc = now;
                sub.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(
                    ex,
                    "ICS calendar feed {SubscriptionId} ({SubscriptionName}) sync failed for user {UserId}.",
                    sub.Id,
                    sub.Name,
                    userId
                );
                sub.LastError = ex.Message;
                warnings.Add($"Feed \"{sub.Name}\" failed: {ex.Message}");
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var conflicts = await scheduleService.RecalculateConflictsAsync(
            userId,
            notifyUser: true,
            cancellationToken
        );

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new
            {
                SyncedAtUtc = now,
                ConflictsDetected = conflicts,
                BlocksUpdatedFromGoogle = blocksUpdatedFromGoogle,
                BlocksRemovedFromGoogle = blocksRemovedFromGoogle,
            },
            cancellationToken
        );

        return new CalendarSyncResultDto(
            syncedGoogleCount,
            syncedIcsCount,
            conflicts,
            warnings,
            now,
            blocksUpdatedFromGoogle,
            blocksRemovedFromGoogle
        );
    }

    public async Task<IReadOnlyList<Guid>> GetActiveSyncUserIdsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var googleUserIds = await dbContext
            .CalendarConnections.AsNoTracking()
            .Where(c => c.EncryptedAccessToken != null)
            .Select(c => c.UserId)
            .ToListAsync(cancellationToken);

        var icsUserIds = await dbContext
            .IcsSubscriptions.AsNoTracking()
            .Where(s => s.IsEnabled)
            .Select(s => s.UserId)
            .ToListAsync(cancellationToken);

        return googleUserIds.Concat(icsUserIds).Distinct().ToList();
    }

    public async Task<IReadOnlyList<AvailableCalendarSourceDto>> GetAvailableConflictSourcesAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var sources = new List<AvailableCalendarSourceDto>();

        var conn = await dbContext
            .CalendarConnections.AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.UserId == userId && c.Provider == CalendarProvider.Google,
                cancellationToken
            );

        if (conn is not null && !string.IsNullOrWhiteSpace(conn.EncryptedAccessToken))
        {
            var available = DeserializeCalendars(conn.AvailableCalendarsJson);
            var calMap = available.ToDictionary(c => c.Id, c => c, StringComparer.Ordinal);
            var selectedIds = DeserializeList(conn.SelectedReadCalendarIdsJson);
            var goalOnlyIds = DeserializeList(conn.GoalOnlyCalendarIdsJson)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var calId in selectedIds.Distinct(StringComparer.Ordinal))
            {
                if (string.Equals(calId, conn.CoachCalendarId, StringComparison.Ordinal))
                {
                    continue;
                }

                var hasMeta = calMap.TryGetValue(calId, out var calInfo);
                if (hasMeta && calInfo!.IsCoachCalendar)
                {
                    continue;
                }

                sources.Add(
                    new AvailableCalendarSourceDto(
                        Key: CalendarSourceKey.ForGoogle(calId),
                        Label: calInfo?.Summary ?? calId,
                        SourceType: "Google",
                        IsDefaultConflictSource: !goalOnlyIds.Contains(calId),
                        IsPrimary: calInfo?.IsPrimary
                            ?? string.Equals(calId, "primary", StringComparison.Ordinal)
                    )
                );
            }
        }

        var icsSubs = await dbContext
            .IcsSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && s.IsEnabled)
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);

        foreach (var sub in icsSubs)
        {
            sources.Add(
                new AvailableCalendarSourceDto(
                    Key: CalendarSourceKey.ForIcs(sub.Id),
                    Label: sub.Name,
                    SourceType: "Ics",
                    IsDefaultConflictSource: sub.IncludeInDefaultConflicts,
                    IsPrimary: false
                )
            );
        }

        return sources;
    }

    public async Task<IReadOnlyList<GoogleCalendarListItemDto>> GetWritableGoogleCalendarsAsync(
        Guid userId,
        bool refresh = false,
        CancellationToken cancellationToken = default
    )
    {
        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (conn is null || string.IsNullOrWhiteSpace(conn.EncryptedAccessToken))
        {
            return [];
        }

        List<GoogleCalendarListItemDto> available;
        if (refresh)
        {
            var accessToken = await EnsureValidAccessTokenAsync(conn, cancellationToken);
            var listed = await googleClient.ListCalendarsAsync(accessToken, cancellationToken);
            available = listed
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
            conn.AvailableCalendarsJson = JsonSerializer.Serialize(available);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            available = DeserializeCalendars(conn.AvailableCalendarsJson);
        }

        return available
            .Where(c =>
                !c.IsPrimary
                && !c.IsCoachCalendar
                && !string.Equals(c.Id, "primary", StringComparison.OrdinalIgnoreCase)
                && (
                    string.IsNullOrWhiteSpace(conn.AccountEmail)
                    || !string.Equals(
                        c.Id,
                        conn.AccountEmail.Trim(),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                && (
                    string.Equals(c.AccessRole, "owner", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.AccessRole, "writer", StringComparison.OrdinalIgnoreCase)
                )
            )
            .OrderBy(c => c.Summary, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<CreatedGoogleCalendarDto> CreateCustomGoogleCalendarAsync(
        Guid userId,
        CreateCustomGoogleCalendarRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var summary = request.Summary?.Trim() ?? string.Empty;
        if (
            string.IsNullOrWhiteSpace(summary)
            || summary.Length > 120
            || string.Equals(summary, "primary", StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new DomainValidationException(
                "Please provide a valid calendar name (1-120 characters, not 'primary').",
                "Invalid calendar name"
            );
        }

        var shareEmail = string.IsNullOrWhiteSpace(request.ShareWithEmail)
            ? null
            : request.ShareWithEmail.Trim();
        if (shareEmail is not null && !MailAddress.TryCreate(shareEmail, out _))
        {
            throw new DomainValidationException(
                "Please provide a valid email address to share the calendar with.",
                "Invalid share email"
            );
        }

        var shareRole = request.ShareRole?.Trim().ToLowerInvariant() ?? "writer";
        if (shareRole is not ("writer" or "reader"))
        {
            throw new DomainValidationException(
                "Share role must be 'writer' or 'reader'.",
                "Invalid share role"
            );
        }

        var conn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Provider == CalendarProvider.Google,
            cancellationToken
        );
        if (conn is null || string.IsNullOrWhiteSpace(conn.EncryptedAccessToken))
        {
            throw new DomainValidationException(
                "Connect Google Calendar before creating a custom calendar.",
                "Google Calendar not connected"
            );
        }

        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var accessToken = await EnsureValidAccessTokenAsync(conn, cancellationToken);
        var created = await googleClient.CreateSecondaryCalendarAsync(
            accessToken,
            summary,
            request.Description,
            prefs.TimeZoneId,
            cancellationToken
        );

        var wasShared = false;
        string? shareWarning = null;
        if (shareEmail is not null)
        {
            if (
                !string.IsNullOrWhiteSpace(conn.AccountEmail)
                && string.Equals(
                    shareEmail,
                    conn.AccountEmail.Trim(),
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                shareWarning = "Calendar created, but it already belongs to your Google account.";
            }
            else
            {
                try
                {
                    await googleClient.ShareCalendarWithUserAsync(
                        accessToken,
                        created.Id,
                        shareEmail,
                        shareRole,
                        cancellationToken
                    );
                    wasShared = true;
                }
                catch (DomainValidationException ex)
                {
                    logger.LogWarning(
                        ex,
                        "Failed sharing custom Google calendar {CalendarId} with {ShareEmail} for user {UserId}.",
                        created.Id,
                        shareEmail,
                        userId
                    );
                    shareWarning =
                        $"Calendar created, but sharing with '{shareEmail}' failed: {ex.Message}";
                }
            }
        }

        var available = DeserializeCalendars(conn.AvailableCalendarsJson);
        if (!available.Any(c => string.Equals(c.Id, created.Id, StringComparison.Ordinal)))
        {
            available.Add(created);
            conn.AvailableCalendarsJson = JsonSerializer.Serialize(available);
        }

        if (request.IncludeInGoalOnlyConflicts)
        {
            var selected = DeserializeList(conn.SelectedReadCalendarIdsJson);
            if (!selected.Contains(created.Id, StringComparer.Ordinal))
            {
                selected.Add(created.Id);
                conn.SelectedReadCalendarIdsJson = JsonSerializer.Serialize(selected);
            }

            var goalOnly = DeserializeList(conn.GoalOnlyCalendarIdsJson);
            if (!goalOnly.Contains(created.Id, StringComparer.Ordinal))
            {
                goalOnly.Add(created.Id);
                conn.GoalOnlyCalendarIdsJson = JsonSerializer.Serialize(goalOnly);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return new CreatedGoogleCalendarDto(
            created,
            wasShared,
            wasShared ? shareEmail : null,
            shareWarning
        );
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

    private string ResolveCallbackUri(string requestDerivedCallback)
    {
        if (
            !string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl)
            && Uri.TryCreate(options.Value.PublicBaseUrl.Trim(), UriKind.Absolute, out var baseUri)
        )
        {
            return new Uri(baseUri, "/api/calendar/google/callback").ToString();
        }

        return requestDerivedCallback;
    }

    private static CalendarConnectionDto MapConnectionDto(
        CalendarConnection conn,
        bool isConfigured
    ) =>
        new(
            conn.Id,
            conn.Provider,
            isConfigured,
            !string.IsNullOrWhiteSpace(conn.EncryptedAccessToken),
            conn.AccountEmail,
            conn.CoachCalendarId,
            conn.CoachCalendarName,
            DeserializeList(conn.SelectedReadCalendarIdsJson),
            DeserializeCalendars(conn.AvailableCalendarsJson),
            conn.LastSyncedAtUtc,
            conn.LastError,
            DeserializeList(conn.GoalOnlyCalendarIdsJson)
        );

    private static IcsSubscriptionDto MapIcsDto(IcsSubscription sub, int eventCount) =>
        new(
            sub.Id,
            sub.Name,
            sub.UrlHostPreview,
            sub.ColorToken,
            sub.IsEnabled,
            sub.LastSyncedAtUtc,
            sub.LastError,
            eventCount,
            sub.CreatedAt,
            sub.ModifiedAt,
            sub.IncludeInDefaultConflicts
        );

    private static List<string> DeserializeList(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool ApplyGoogleTimeChangeIfNeeded(
        ScheduledBlock block,
        GoogleExternalEventItem googleItem,
        TimeZoneInfo userTz
    )
    {
        if (googleItem.IsAllDay || googleItem.EndUtc <= googleItem.StartUtc)
        {
            return false;
        }

        var googleStart = googleItem.StartUtc.ToUniversalTime();
        var googleEnd = googleItem.EndUtc.ToUniversalTime();
        if (
            Math.Abs((googleStart - block.StartUtc).TotalSeconds) < 1
            && Math.Abs((googleEnd - block.EndUtc).TotalSeconds) < 1
        )
        {
            return false;
        }

        block.StartUtc = googleStart;
        block.EndUtc = googleEnd;
        block.LocalDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(googleStart, userTz).DateTime
        );
        block.Status = ScheduledBlockStatus.Synced;
        return true;
    }

    private static List<GoogleCalendarListItemDto> DeserializeCalendars(string json)
    {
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
