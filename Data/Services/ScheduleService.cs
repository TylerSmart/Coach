using System.Globalization;
using System.Text.Json;
using App.Core.Analytics;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public sealed class ScheduleService(
    AppDbContext dbContext,
    ICoachPreferencesService preferencesService,
    IHabitService habitService,
    INotificationService notificationService,
    ICoachRealtimeNotifier realtimeNotifier,
    IGoogleCalendarClient googleClient,
    ICalendarSecretProtector secretProtector,
    ILogger<ScheduleService> logger
) : IScheduleService
{
    public async Task<DayScheduleDto> GetScheduleAsync(
        Guid userId,
        DateOnly? startDate = null,
        int days = 1,
        CancellationToken cancellationToken = default
    )
    {
        var clampedDays = Math.Clamp(days, 1, 7);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);
        var effectiveStart =
            startDate
            ?? await preferencesService.GetUserLocalDateAsync(
                userId,
                DateTimeOffset.UtcNow,
                cancellationToken
            );
        var effectiveEnd = effectiveStart.AddDays(clampedDays - 1);

        return await BuildScheduleDtoAsync(
            userId,
            effectiveStart,
            effectiveEnd,
            userTz,
            prefs.TimeZoneId,
            [],
            cancellationToken
        );
    }

    public async Task<DayScheduleDto> ProposeScheduleAsync(
        Guid userId,
        ProposeScheduleRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var (schedule, _, _) = await ProposeScheduleInternalAsync(
            userId,
            request,
            rationale: "Deterministic free-slot proposal",
            effectiveNowUtc: DateTimeOffset.UtcNow,
            emitRealtimeIfEmpty: true,
            cancellationToken
        );

        return schedule;
    }

    public async Task<AutoProposePassResultDto> RunDailyAutoProposePassAsync(
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    )
    {
        var nowUtc = utcNow ?? DateTimeOffset.UtcNow;

        var candidates = await dbContext
            .UserCoachPreferences.AsNoTracking()
            .Where(p => p.AutoProposeScheduleEnabled)
            .Select(p => new
            {
                p.UserId,
                p.TimeZoneId,
                p.AutoProposeTimeLocal,
                p.LastAutoProposedLocalDate,
                p.AutoProposeHorizonDays,
                p.EnableAutoProposePush,
                p.QuietHoursStartLocal,
                p.QuietHoursEndLocal,
            })
            .ToListAsync(cancellationToken);

        var usersEvaluated = 0;
        var usersProposed = 0;
        var blocksProposed = 0;
        var notificationsSent = 0;

        foreach (var candidate in candidates)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var tz = CoachServiceHelpers.ResolveTimeZone(candidate.TimeZoneId);
            var localDt = TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime;
            var localDate = DateOnly.FromDateTime(localDt);
            var localTime = TimeOnly.FromDateTime(localDt);

            var autoProposeTime = TimeOnly.TryParseExact(
                candidate.AutoProposeTimeLocal?.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedTime
            )
                ? parsedTime
                : new TimeOnly(7, 0);

            if (localTime < autoProposeTime || candidate.LastAutoProposedLocalDate == localDate)
            {
                continue;
            }

            usersEvaluated++;

            try
            {
                var horizonDays = Math.Clamp(candidate.AutoProposeHorizonDays, 1, 7);
                var (schedule, newlyCreatedCount, newlyCreatedBlocks) =
                    await ProposeScheduleInternalAsync(
                        candidate.UserId,
                        new ProposeScheduleRequest(
                            StartDate: localDate,
                            Days: horizonDays,
                            ReplaceExistingProposals: false,
                            IncludeMilestones: true
                        ),
                        rationale: $"Automatic {horizonDays}-day rolling proposal",
                        effectiveNowUtc: nowUtc,
                        emitRealtimeIfEmpty: false,
                        cancellationToken
                    );

                var trackedPrefs = await dbContext.UserCoachPreferences.FirstOrDefaultAsync(
                    p => p.UserId == candidate.UserId,
                    cancellationToken
                );
                if (trackedPrefs is not null)
                {
                    trackedPrefs.LastAutoProposedLocalDate = localDate;
                    trackedPrefs.LastAutoProposedAtUtc = nowUtc;
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                if (newlyCreatedCount > 0)
                {
                    usersProposed++;
                    blocksProposed += newlyCreatedCount;

                    if (candidate.EnableAutoProposePush)
                    {
                        var inQuietHours = CoachNudgeEvaluator.IsWithinQuietHours(
                            localTime,
                            candidate.QuietHoursStartLocal,
                            candidate.QuietHoursEndLocal
                        );

                        var first = newlyCreatedBlocks[0];
                        var title =
                            newlyCreatedCount == 1
                                ? $"Proposed: {first.Title}"
                                : $"{newlyCreatedCount} Coach blocks proposed";
                        var baseBody =
                            newlyCreatedCount == 1
                                ? $"Added to your rolling {horizonDays}-day schedule for {first.LocalDate.ToString("ddd, MMM d", CultureInfo.InvariantCulture)}. Review and confirm in Schedule."
                                : $"Your rolling {horizonDays}-day schedule has {newlyCreatedCount} new draft block(s) ready to confirm.";
                        var body =
                            schedule.UnplacedItems.Count > 0
                                ? $"{baseBody} {schedule.UnplacedItems.Count} item(s) could not fit."
                                : baseBody;

                        var created = await notificationService.NotifyAsync(
                            new CreateNotificationInput(
                                UserId: candidate.UserId,
                                Type: NotificationType.General,
                                Title: title,
                                Body: body,
                                ActionUrl: "/schedule?days=7",
                                DeduplicationKey: $"coach-autopropose-{candidate.UserId:N}-{localDate:yyyyMMdd}",
                                BridgeToWebPush: !inQuietHours
                            ),
                            cancellationToken
                        );

                        if (created)
                        {
                            notificationsSent++;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Daily auto-propose pass failed for user {UserId}.",
                    candidate.UserId
                );
                dbContext.ChangeTracker.Clear();
            }
        }

        return new AutoProposePassResultDto(
            usersEvaluated,
            usersProposed,
            blocksProposed,
            notificationsSent
        );
    }

    private async Task<(
        DayScheduleDto Schedule,
        int NewlyCreatedCount,
        IReadOnlyList<ScheduledBlock> NewlyCreatedBlocks
    )> ProposeScheduleInternalAsync(
        Guid userId,
        ProposeScheduleRequest request,
        string rationale,
        DateTimeOffset effectiveNowUtc,
        bool emitRealtimeIfEmpty,
        CancellationToken cancellationToken
    )
    {
        var clampedDays = Math.Clamp(request.Days, 1, 7);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);
        var today = await preferencesService.GetUserLocalDateAsync(
            userId,
            effectiveNowUtc,
            cancellationToken
        );
        var effectiveStart = request.StartDate ?? today;
        var effectiveEnd = effectiveStart.AddDays(clampedDays - 1);

        var activeStart = CoachServiceHelpers.ParseRequiredTime(
            prefs.ActiveDayStartLocal,
            nameof(prefs.ActiveDayStartLocal)
        );
        var activeEnd = CoachServiceHelpers.ParseRequiredTime(
            prefs.ActiveDayEndLocal,
            nameof(prefs.ActiveDayEndLocal)
        );

        if (request.ReplaceExistingProposals)
        {
            var staleProposals = await dbContext
                .ScheduledBlocks.Where(b =>
                    b.UserId == userId
                    && b.Status == ScheduledBlockStatus.Proposed
                    && b.LocalDate >= effectiveStart
                    && b.LocalDate <= effectiveEnd
                )
                .ToListAsync(cancellationToken);
            if (staleProposals.Count > 0)
            {
                dbContext.ScheduledBlocks.RemoveRange(staleProposals);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        var habits = await dbContext
            .Habits.AsNoTracking()
            .Include(h => h.Goal)
            .Include(h => h.Shares)
            .Where(h =>
                (
                    h.UserId == userId
                    || h.Shares.Any(s =>
                        s.UserId == userId
                        && s.Status == ShareStatus.Accepted
                        && s.Role == ShareRole.Collaborator
                    )
                ) && (h.UserId != userId || !h.IsArchived)
            )
            .OrderBy(h => h.RoutineOrder ?? int.MaxValue)
            .ThenBy(h => h.CreatedAt)
            .ToListAsync(cancellationToken);

        var scopeContext = await LoadCalendarScopeContextAsync(userId, cancellationToken);

        var routines = await dbContext
            .RoutineStacks.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsArchived && r.ScheduleAsSingleBlock)
            .OrderBy(r => r.SortOrder)
            .ToListAsync(cancellationToken);

        var vacationWindows = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(v => v.Habits)
            .Where(v =>
                v.UserId == userId && v.EndDate >= effectiveStart && v.StartDate <= effectiveEnd
            )
            .ToListAsync(cancellationToken);

        var weekRangeStart = AdherenceCalculator.GetMondayOfWeek(effectiveStart);
        var weekRangeEnd = AdherenceCalculator.GetMondayOfWeek(effectiveEnd).AddDays(6);

        var sharedCompletionHabitIds = habits
            .Where(h => h.SharingMode == HabitSharingMode.SharedCompletion)
            .Select(h => h.Id)
            .ToHashSet();

        var rawRecentLogs = await dbContext
            .HabitLogs.AsNoTracking()
            .Where(l =>
                (l.UserId == userId || sharedCompletionHabitIds.Contains(l.HabitId))
                && l.LocalDate >= weekRangeStart
                && l.LocalDate <= weekRangeEnd
            )
            .ToListAsync(cancellationToken);

        var rawLogsByHabit = rawRecentLogs
            .GroupBy(l => l.HabitId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var recentLogs = habits
            .SelectMany(h =>
                CoachServiceHelpers.SelectLogsForHabit(
                    h,
                    userId,
                    h.UserId == userId ? ShareAccessRole.Owner : ShareAccessRole.Collaborator,
                    rawLogsByHabit.GetValueOrDefault(h.Id) ?? []
                )
            )
            .ToList();

        var milestones = request.IncludeMilestones
            ? await dbContext
                .GoalMilestones.AsNoTracking()
                .Include(m => m.Goal)
                .Where(m =>
                    (
                        m.Goal.UserId == userId
                        || m.Goal.Shares.Any(s =>
                            s.UserId == userId
                            && s.Status == ShareStatus.Accepted
                            && s.Role == ShareRole.Collaborator
                        )
                    )
                    && !m.IsCompleted
                    && m.Goal.Status == GoalStatus.Active
                    && m.EstimatedMinutes != null
                    && m.EstimatedMinutes > 0
                    && m.DueDate != null
                    && m.DueDate <= effectiveEnd
                )
                .OrderBy(m => m.DueDate)
                .ToListAsync(cancellationToken)
            : [];

        var milestoneIds = milestones.Select(m => m.Id).ToList();
        var scheduledMilestoneIds =
            milestoneIds.Count == 0
                ? new HashSet<Guid>()
                : (
                    await dbContext
                        .ScheduledBlocks.AsNoTracking()
                        .Where(b =>
                            b.UserId == userId
                            && b.GoalMilestoneId != null
                            && milestoneIds.Contains(b.GoalMilestoneId.Value)
                            && b.Status != ScheduledBlockStatus.Skipped
                        )
                        .Select(b => b.GoalMilestoneId!.Value)
                        .ToListAsync(cancellationToken)
                ).ToHashSet();

        var rangeStartUtc = DeterministicScheduler.LocalToUtc(
            effectiveStart,
            TimeOnly.MinValue,
            userTz
        );
        var rangeEndUtc = DeterministicScheduler.LocalToUtc(
            effectiveEnd.AddDays(1),
            TimeOnly.MinValue,
            userTz
        );

        var externalEvents = await dbContext
            .ExternalCalendarEvents.AsNoTracking()
            .Where(e =>
                e.UserId == userId
                && e.StartUtc < rangeEndUtc
                && e.EndUtc > rangeStartUtc
                && e.BusyState != ExternalEventBusyState.Free
                && !e.IsCoachOwned
            )
            .ToListAsync(cancellationToken);

        var existingWeekBlocks = await dbContext
            .ScheduledBlocks.AsNoTracking()
            .Where(b =>
                b.UserId == userId
                && b.LocalDate >= weekRangeStart
                && b.LocalDate <= weekRangeEnd
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToListAsync(cancellationToken);

        var routineHabitsForProposal = habits
            .Where(h => h.UserId == userId && h.RoutineStackId.HasValue)
            .GroupBy(h => h.RoutineStackId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        if (!request.ReplaceExistingProposals && vacationWindows.Count > 0)
        {
            var pausedProposedIds = existingWeekBlocks
                .Where(b =>
                    b.Status == ScheduledBlockStatus.Proposed
                    && b.LocalDate >= effectiveStart
                    && b.LocalDate <= effectiveEnd
                    && CoachServiceHelpers.IsBlockPausedByVacation(
                        b.HabitId,
                        b.RoutineStackId,
                        b.LocalDate,
                        vacationWindows,
                        routineHabitsForProposal
                    )
                )
                .Select(b => b.Id)
                .ToHashSet();

            if (pausedProposedIds.Count > 0)
            {
                var pausedProposedEntities = await dbContext
                    .ScheduledBlocks.Where(b => pausedProposedIds.Contains(b.Id))
                    .ToListAsync(cancellationToken);
                if (pausedProposedEntities.Count > 0)
                {
                    dbContext.ScheduledBlocks.RemoveRange(pausedProposedEntities);
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                existingWeekBlocks = existingWeekBlocks
                    .Where(b => !pausedProposedIds.Contains(b.Id))
                    .ToList();
            }
        }

        var existingBlocks = existingWeekBlocks
            .Where(b => b.LocalDate >= effectiveStart && b.LocalDate <= effectiveEnd)
            .ToList();

        var routineMemberHabitIds = habits
            .Where(h => h.RoutineStackId.HasValue)
            .GroupBy(h => h.RoutineStackId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(h => h.Id).ToList());

        var timesPerWeekCovered =
            new Dictionary<(Guid HabitId, DateOnly WeekMonday), HashSet<DateOnly>>();

        foreach (var log in recentLogs)
        {
            if (log.Status is HabitLogStatus.Full or HabitLogStatus.MinimumViable)
            {
                MarkWeekCoverage(timesPerWeekCovered, log.HabitId, log.LocalDate);
            }
        }

        foreach (var block in existingWeekBlocks)
        {
            if (block.HabitId.HasValue)
            {
                MarkWeekCoverage(timesPerWeekCovered, block.HabitId.Value, block.LocalDate);
            }

            if (
                block.RoutineStackId.HasValue
                && routineMemberHabitIds.TryGetValue(block.RoutineStackId.Value, out var memberIds)
            )
            {
                foreach (var mhId in memberIds)
                {
                    MarkWeekCoverage(timesPerWeekCovered, mhId, block.LocalDate);
                }
            }
        }

        var unplacedAll = new List<UnplacedScheduleItemDto>();
        var newlyCreatedBlocks = new List<ScheduledBlock>();

        for (var i = 0; i < clampedDays; i++)
        {
            var date = effectiveStart.AddDays(i);
            var dayBlocks = existingBlocks.Where(b => b.LocalDate == date).ToList();
            var routineDueHabitIdsForDate = new Dictionary<Guid, List<Guid>>();
            var candidates = BuildCandidatesForDate(
                userId,
                date,
                today,
                habits,
                routines,
                milestones,
                vacationWindows,
                recentLogs,
                dayBlocks,
                scopeContext.DefaultSourceKeys,
                timesPerWeekCovered,
                scheduledMilestoneIds,
                routineDueHabitIdsForDate
            );

            if (candidates.Count == 0)
            {
                continue;
            }

            var dayStartUtc = DeterministicScheduler.LocalToUtc(date, TimeOnly.MinValue, userTz);
            var dayEndUtc = DeterministicScheduler.LocalToUtc(
                date.AddDays(1),
                TimeOnly.MinValue,
                userTz
            );

            var busy = externalEvents
                .Where(e => e.StartUtc < dayEndUtc && e.EndUtc > dayStartUtc)
                .Select(e => new ScheduleBusyInterval(
                    e.StartUtc,
                    e.EndUtc,
                    e.Title,
                    0,
                    CalendarSourceKey.ForEvent(
                        e.SourceType,
                        e.ExternalCalendarId,
                        e.IcsSubscriptionId
                    )
                ))
                .Concat(
                    dayBlocks.Select(b => new ScheduleBusyInterval(
                        b.StartUtc,
                        b.EndUtc,
                        b.Title,
                        b.BufferMinutes
                    ))
                )
                .ToList();

            var effectiveStartTime = activeStart;
            if (date == today)
            {
                var nowLocal = TimeOnly.FromDateTime(
                    TimeZoneInfo.ConvertTime(effectiveNowUtc, userTz).DateTime
                );
                if (nowLocal > effectiveStartTime)
                {
                    var nextQuarterMinutes =
                        ((nowLocal.Hour * 60 + nowLocal.Minute + 14) / 15) * 15;
                    if (nextQuarterMinutes < 24 * 60)
                    {
                        var rounded = new TimeOnly(
                            nextQuarterMinutes / 60,
                            nextQuarterMinutes % 60
                        );
                        if (rounded > effectiveStartTime && rounded < activeEnd)
                        {
                            effectiveStartTime = rounded;
                        }
                    }
                    else
                    {
                        effectiveStartTime = activeEnd;
                    }
                }
            }

            var proposal = DeterministicScheduler.ProposeSlotsForDay(
                date,
                userTz,
                effectiveStartTime,
                activeEnd,
                prefs.EnergyPeakWindow,
                busy,
                candidates
            );

            foreach (var p in proposal.Placements)
            {
                var entity = new ScheduledBlock
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    HabitId = p.Candidate.HabitId,
                    RoutineStackId = p.Candidate.RoutineStackId,
                    GoalMilestoneId = p.Candidate.GoalMilestoneId,
                    Title = p.Candidate.Title,
                    LocalDate = p.LocalDate,
                    StartUtc = p.StartUtc,
                    EndUtc = p.EndUtc,
                    BufferMinutes = p.Candidate.BufferMinutes,
                    Status = ScheduledBlockStatus.Proposed,
                    HasConflict = false,
                    AiRationale = rationale,
                };
                dbContext.ScheduledBlocks.Add(entity);
                newlyCreatedBlocks.Add(entity);

                if (p.Candidate.HabitId.HasValue)
                {
                    MarkWeekCoverage(timesPerWeekCovered, p.Candidate.HabitId.Value, p.LocalDate);
                }

                if (
                    p.Candidate.RoutineStackId.HasValue
                    && routineDueHabitIdsForDate.TryGetValue(
                        p.Candidate.RoutineStackId.Value,
                        out var scheduledMemberIds
                    )
                )
                {
                    foreach (var memberHabitId in scheduledMemberIds)
                    {
                        MarkWeekCoverage(timesPerWeekCovered, memberHabitId, p.LocalDate);
                    }
                }

                if (p.Candidate.GoalMilestoneId.HasValue)
                {
                    scheduledMilestoneIds.Add(p.Candidate.GoalMilestoneId.Value);
                }
            }

            unplacedAll.AddRange(proposal.Unplaced);
        }

        if (newlyCreatedBlocks.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (emitRealtimeIfEmpty || newlyCreatedBlocks.Count > 0)
        {
            await realtimeNotifier.NotifyUserAsync(
                userId,
                CoachRealtimeEvents.ScheduleUpdated,
                new { StartDate = effectiveStart, EndDate = effectiveEnd },
                cancellationToken
            );
        }

        string? emptyProposalHint = null;
        if (newlyCreatedBlocks.Count == 0 && unplacedAll.Count == 0)
        {
            var hasAnyAutoScheduledSource =
                habits.Any(h =>
                    h.AutoScheduleEnabled && h.CadenceType != HabitCadenceType.Unscheduled
                )
                || routines.Count > 0
                || milestones.Count > 0;

            if (!hasAnyAutoScheduledSource)
            {
                emptyProposalHint =
                    "No habits have Auto-Schedule enabled yet. Turn on Auto-Schedule in a habit's Schedule step, or enable 'Schedule as single block' on a Routine Stack.";
            }
            else if (effectiveEnd < today)
            {
                emptyProposalHint =
                    "Selected dates are in the past. Switch to Today or upcoming days to propose blocks.";
            }
            else
            {
                emptyProposalHint =
                    "All auto-scheduled items in this range are already placed, completed, or paused.";
            }
        }
        else if (newlyCreatedBlocks.Count == 0 && unplacedAll.Count > 0)
        {
            emptyProposalHint =
                $"Could not fit {unplacedAll.Count} item(s) into the remaining open slots for this range — try tomorrow or adjust your active day window.";
        }

        var schedule = await BuildScheduleDtoAsync(
            userId,
            effectiveStart,
            effectiveEnd,
            userTz,
            prefs.TimeZoneId,
            unplacedAll,
            cancellationToken,
            emptyProposalHint
        );

        return (schedule, newlyCreatedBlocks.Count, newlyCreatedBlocks);
    }

    private static void MarkWeekCoverage(
        Dictionary<(Guid HabitId, DateOnly WeekMonday), HashSet<DateOnly>> map,
        Guid habitId,
        DateOnly date
    )
    {
        var key = (habitId, AdherenceCalculator.GetMondayOfWeek(date));
        if (!map.TryGetValue(key, out var dates))
        {
            dates = [];
            map[key] = dates;
        }
        dates.Add(date);
    }

    public async Task<DayScheduleDto> ConfirmBlocksAsync(
        Guid userId,
        ConfirmScheduleBlocksRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = dbContext.ScheduledBlocks.Where(b =>
            b.UserId == userId
            && (
                b.Status == ScheduledBlockStatus.Proposed
                || b.Status == ScheduledBlockStatus.Confirmed
            )
        );

        if (request.BlockIds is { Count: > 0 })
        {
            var idSet = request.BlockIds.ToHashSet();
            query = query.Where(b => idSet.Contains(b.Id));
        }
        else
        {
            query = query.Where(b => b.Status == ScheduledBlockStatus.Proposed);
        }

        var blocks = await query.OrderBy(b => b.StartUtc).ToListAsync(cancellationToken);
        if (blocks.Count == 0)
        {
            return await GetScheduleAsync(userId, null, 1, cancellationToken);
        }

        CalendarConnection? googleConn = null;
        string? accessToken = null;
        if (request.SyncToGoogleCalendar)
        {
            googleConn = await dbContext.CalendarConnections.FirstOrDefaultAsync(
                c => c.UserId == userId && c.Provider == CalendarProvider.Google,
                cancellationToken
            );
            if (
                googleConn is not null
                && !string.IsNullOrWhiteSpace(googleConn.CoachCalendarId)
                && !string.IsNullOrWhiteSpace(googleConn.EncryptedAccessToken)
            )
            {
                try
                {
                    accessToken = await EnsureValidAccessTokenAsync(googleConn, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(
                        ex,
                        "Failed refreshing Google OAuth access token for user {UserId}.",
                        userId
                    );
                    throw;
                }
            }
        }

        Dictionary<Guid, BlockGoogleSyncSpec>? specsByBlockId = null;
        if (accessToken is not null && googleConn?.CoachCalendarId is not null)
        {
            specsByBlockId = await BlockCalendarReminderLoader.ResolveSyncSpecsForBlocksAsync(
                dbContext,
                userId,
                googleConn,
                blocks,
                cancellationToken
            );
        }

        foreach (var block in blocks)
        {
            block.Status = ScheduledBlockStatus.Confirmed;
            if (accessToken is not null && googleConn?.CoachCalendarId is not null)
            {
                var spec =
                    specsByBlockId?.GetValueOrDefault(
                        block.Id,
                        new BlockGoogleSyncSpec(
                            GoogleCalendarEventReminder.CalendarDefault,
                            googleConn.CoachCalendarId
                        )
                    )
                    ?? new BlockGoogleSyncSpec(
                        GoogleCalendarEventReminder.CalendarDefault,
                        googleConn.CoachCalendarId
                    );
                var currentCalId = !string.IsNullOrWhiteSpace(block.ExternalGoogleCalendarId)
                    ? block.ExternalGoogleCalendarId
                    : googleConn.CoachCalendarId;

                if (
                    !string.IsNullOrWhiteSpace(block.ExternalGoogleEventId)
                    && !string.Equals(currentCalId, spec.TargetCalendarId, StringComparison.Ordinal)
                )
                {
                    var oldEventId = block.ExternalGoogleEventId;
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
                    block.Status = ScheduledBlockStatus.Synced;

                    try
                    {
                        await googleClient.DeleteCoachEventAsync(
                            accessToken,
                            currentCalId,
                            oldEventId,
                            cancellationToken
                        );
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(
                            ex,
                            "Failed deleting old Google event {EventId} from calendar {CalendarId} after migrating block {BlockId}",
                            oldEventId,
                            currentCalId,
                            block.Id
                        );
                    }
                }
                else
                {
                    var googleEventId = await googleClient.UpsertCoachEventAsync(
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
                    block.ExternalGoogleEventId = googleEventId;
                    block.ExternalGoogleCalendarId = spec.TargetCalendarId;
                    block.Status = ScheduledBlockStatus.Synced;
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateConflictsAsync(userId, notifyUser: false, cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { ConfirmedCount = blocks.Count },
            cancellationToken
        );

        var minDate = blocks.Min(b => b.LocalDate);
        var maxDate = blocks.Max(b => b.LocalDate);
        var spanDays = Math.Clamp(maxDate.DayNumber - minDate.DayNumber + 1, 1, 7);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);

        return await BuildScheduleDtoAsync(
            userId,
            minDate,
            minDate.AddDays(spanDays - 1),
            userTz,
            prefs.TimeZoneId,
            [],
            cancellationToken
        );
    }

    public async Task<ScheduledBlockDto> CreateBlockAsync(
        Guid userId,
        CreateOrUpdateBlockRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateBlockTiming(request.Title, request.StartUtc, request.EndUtc);
        await ValidateBlockLinksAsync(userId, request, cancellationToken);

        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);
        var localDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(request.StartUtc, userTz).DateTime
        );

        var entity = new ScheduledBlock
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            HabitId = request.HabitId,
            RoutineStackId = request.RoutineStackId,
            GoalMilestoneId = request.GoalMilestoneId,
            Title = request.Title.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            LocalDate = localDate,
            StartUtc = request.StartUtc.ToUniversalTime(),
            EndUtc = request.EndUtc.ToUniversalTime(),
            BufferMinutes = request.BufferMinutes,
            Status = ScheduledBlockStatus.Confirmed,
            IsMinimumViable = request.IsMinimumViable,
        };

        dbContext.ScheduledBlocks.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateConflictsAsync(userId, notifyUser: false, cancellationToken);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { entity.Id },
            cancellationToken
        );

        return await GetBlockDtoAsync(entity.Id, cancellationToken);
    }

    public async Task<ScheduledBlockDto?> UpdateBlockAsync(
        Guid userId,
        Guid blockId,
        CreateOrUpdateBlockRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateBlockTiming(request.Title, request.StartUtc, request.EndUtc);
        await ValidateBlockLinksAsync(userId, request, cancellationToken);

        var entity = await dbContext.ScheduledBlocks.FirstOrDefaultAsync(
            b => b.Id == blockId,
            cancellationToken
        );
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to update this block.");
        }

        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);

        entity.Title = request.Title.Trim();
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        entity.StartUtc = request.StartUtc.ToUniversalTime();
        entity.EndUtc = request.EndUtc.ToUniversalTime();
        entity.LocalDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(entity.StartUtc, userTz).DateTime
        );
        entity.BufferMinutes = request.BufferMinutes;
        entity.HabitId = request.HabitId;
        entity.RoutineStackId = request.RoutineStackId;
        entity.GoalMilestoneId = request.GoalMilestoneId;
        entity.IsMinimumViable = request.IsMinimumViable;

        if (!string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId))
        {
            await TrySyncUpdatedBlockToGoogleAsync(userId, entity, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateConflictsAsync(userId, notifyUser: false, cancellationToken);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { entity.Id },
            cancellationToken
        );

        return await GetBlockDtoAsync(entity.Id, cancellationToken);
    }

    public async Task<bool> DeleteBlockAsync(
        Guid userId,
        Guid blockId,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.ScheduledBlocks.FirstOrDefaultAsync(
            b => b.Id == blockId,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to delete this block.");
        }

        if (!string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId))
        {
            await TryDeleteGoogleEventAsync(
                userId,
                entity.ExternalGoogleCalendarId,
                entity.ExternalGoogleEventId,
                cancellationToken
            );
        }

        dbContext.ScheduledBlocks.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { DeletedId = blockId },
            cancellationToken
        );
        return true;
    }

    public async Task<ScheduledBlockDto?> CompleteBlockAsync(
        Guid userId,
        Guid blockId,
        CompleteScheduledBlockRequest? request = null,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext
            .ScheduledBlocks.Include(b => b.Habit)
            .Include(b => b.RoutineStack)
            .Include(b => b.GoalMilestone)
            .FirstOrDefaultAsync(b => b.Id == blockId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to complete this block.");
        }

        entity.Status = ScheduledBlockStatus.Completed;
        entity.HasConflict = false;
        entity.ConflictReason = null;
        if (request?.AsMinimumViable == true)
        {
            entity.IsMinimumViable = true;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var durationSeconds = Math.Max(
            60,
            (int)Math.Round((entity.EndUtc - entity.StartUtc).TotalSeconds)
        );
        var logStatus = entity.IsMinimumViable ? HabitLogStatus.MinimumViable : HabitLogStatus.Full;

        if (entity.HabitId.HasValue)
        {
            var effectiveLogUserId =
                entity.Habit?.SharingMode == HabitSharingMode.SharedCompletion
                    ? entity.Habit.UserId
                    : userId;

            var alreadyCompleted = await dbContext
                .HabitLogs.AsNoTracking()
                .AnyAsync(
                    l =>
                        l.UserId == effectiveLogUserId
                        && l.HabitId == entity.HabitId.Value
                        && l.LocalDate == entity.LocalDate
                        && (
                            l.Status == HabitLogStatus.Full
                            || l.Status == HabitLogStatus.MinimumViable
                        ),
                    cancellationToken
                );

            if (!alreadyCompleted)
            {
                decimal? loggedValue = null;
                if (entity.Habit?.Kind == HabitKind.Quantitative)
                {
                    loggedValue = entity.IsMinimumViable
                        ? entity.Habit.MinimumViableTarget
                        : entity.Habit.TargetValue;
                }

                await habitService.RecordLogAsync(
                    userId,
                    entity.HabitId.Value,
                    new RecordHabitLogRequest(
                        LocalDate: entity.LocalDate,
                        Status: logStatus,
                        LoggedValue: loggedValue,
                        DurationSeconds: durationSeconds,
                        Note: request?.Note
                    ),
                    cancellationToken
                );
            }
        }

        if (
            entity.GoalMilestoneId.HasValue
            && entity.GoalMilestone is not null
            && !entity.GoalMilestone.IsCompleted
        )
        {
            entity.GoalMilestone.IsCompleted = true;
            entity.GoalMilestone.CompletedAtUtc = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            var goalParticipantIds = await dbContext
                .GoalShares.AsNoTracking()
                .Where(s =>
                    s.GoalId == entity.GoalMilestone.GoalId && s.Status == ShareStatus.Accepted
                )
                .Select(s => s.UserId)
                .ToListAsync(cancellationToken);
            var goalOwnerId = await dbContext
                .Goals.AsNoTracking()
                .Where(g => g.Id == entity.GoalMilestone.GoalId)
                .Select(g => g.UserId)
                .FirstOrDefaultAsync(cancellationToken);
            if (goalOwnerId != Guid.Empty)
            {
                goalParticipantIds.Add(goalOwnerId);
            }
            goalParticipantIds.Add(userId);

            await realtimeNotifier.NotifyUsersAsync(
                goalParticipantIds,
                CoachRealtimeEvents.GoalChanged,
                new { Id = entity.GoalMilestone.GoalId },
                cancellationToken
            );
        }

        if (entity.RoutineStackId.HasValue)
        {
            var memberHabits = await dbContext
                .Habits.AsNoTracking()
                .Where(h =>
                    h.UserId == userId
                    && h.RoutineStackId == entity.RoutineStackId.Value
                    && !h.IsArchived
                )
                .ToListAsync(cancellationToken);

            if (memberHabits.Count > 0)
            {
                var memberIds = memberHabits.Select(h => h.Id).ToList();
                var completedMemberIds = await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        l.UserId == userId
                        && l.LocalDate == entity.LocalDate
                        && memberIds.Contains(l.HabitId)
                        && (
                            l.Status == HabitLogStatus.Full
                            || l.Status == HabitLogStatus.MinimumViable
                        )
                    )
                    .Select(l => l.HabitId)
                    .ToListAsync(cancellationToken);

                var completedSet = completedMemberIds.ToHashSet();
                foreach (var member in memberHabits)
                {
                    if (completedSet.Contains(member.Id))
                    {
                        continue;
                    }

                    decimal? memberValue = null;
                    if (member.Kind == HabitKind.Quantitative)
                    {
                        memberValue = entity.IsMinimumViable
                            ? member.MinimumViableTarget
                            : member.TargetValue;
                    }

                    await habitService.RecordLogAsync(
                        userId,
                        member.Id,
                        new RecordHabitLogRequest(
                            LocalDate: entity.LocalDate,
                            Status: logStatus,
                            LoggedValue: memberValue,
                            DurationSeconds: durationSeconds,
                            Note: request?.Note
                        ),
                        cancellationToken
                    );
                }
            }
        }

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { entity.Id, Action = "Complete" },
            cancellationToken
        );

        return await GetBlockDtoAsync(entity.Id, cancellationToken);
    }

    public async Task<ScheduledBlockDto?> RescheduleBlockAsync(
        Guid userId,
        Guid blockId,
        RescheduleBlockRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext
            .ScheduledBlocks.Include(b => b.Habit)
                .ThenInclude(h => h!.Goal)
            .Include(b => b.RoutineStack)
            .Include(b => b.GoalMilestone)
                .ThenInclude(m => m!.Goal)
            .FirstOrDefaultAsync(b => b.Id == blockId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to reschedule this block.");
        }

        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);
        var activeStart = CoachServiceHelpers.ParseRequiredTime(
            prefs.ActiveDayStartLocal,
            nameof(prefs.ActiveDayStartLocal)
        );
        var activeEnd = CoachServiceHelpers.ParseRequiredTime(
            prefs.ActiveDayEndLocal,
            nameof(prefs.ActiveDayEndLocal)
        );

        var currentMinutes = Math.Max(
            5,
            (int)Math.Round((entity.EndUtc - entity.StartUtc).TotalMinutes)
        );
        var durationMins = currentMinutes;

        if (request.ShrinkToMinimumViable)
        {
            durationMins = Math.Clamp(Math.Min(15, currentMinutes / 2), 5, 30);
            if (!string.IsNullOrWhiteSpace(entity.Habit?.MinimumViableTitle))
            {
                entity.Title = entity.Habit.MinimumViableTitle;
            }
            else if (!entity.IsMinimumViable)
            {
                entity.Title = $"{entity.Title} (Min Viable)";
            }

            entity.IsMinimumViable = true;
        }

        if (request.CustomStartUtc.HasValue && request.CustomEndUtc.HasValue)
        {
            if (request.CustomEndUtc.Value <= request.CustomStartUtc.Value)
            {
                throw new DomainValidationException(
                    "End time must be after start time.",
                    "Invalid custom time"
                );
            }

            entity.StartUtc = request.CustomStartUtc.Value.ToUniversalTime();
            entity.EndUtc = request.CustomEndUtc.Value.ToUniversalTime();
            entity.LocalDate = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(entity.StartUtc, userTz).DateTime
            );
        }
        else
        {
            Dictionary<Guid, List<Habit>> routineHabitsById = entity.RoutineStackId.HasValue
                ? await LoadRoutineHabitsMapAsync(
                    userId,
                    [entity.RoutineStackId.Value],
                    cancellationToken
                )
                : [];

            var isDaily = IsDailyBlock(entity, routineHabitsById);
            var effectiveScope =
                request.Scope == RescheduleBlockScope.Auto
                    ? (
                        isDaily
                            ? RescheduleBlockScope.LaterToday
                            : RescheduleBlockScope.LaterThisWeek
                    )
                    : request.Scope;

            var preferredWindows = BuildPreferredWindowsForBlock(entity);
            var nowUtc = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, userTz).DateTime);
            var anchorDate = entity.LocalDate > today ? entity.LocalDate : today;

            DateOnly searchStartDate;
            int searchDays;
            DateTimeOffset minimumStartUtc;
            Func<DateOnly, bool>? isDateAllowed = null;

            if (effectiveScope == RescheduleBlockScope.LaterToday)
            {
                searchStartDate = anchorDate;
                searchDays = 1;
                minimumStartUtc =
                    nowUtc > entity.StartUtc ? nowUtc : entity.StartUtc.AddMinutes(15);
            }
            else
            {
                if (request.Scope == RescheduleBlockScope.LaterThisWeek)
                {
                    searchStartDate = anchorDate.AddDays(1);
                    searchDays = 6;
                    minimumStartUtc = DeterministicScheduler.LocalToUtc(
                        searchStartDate,
                        activeStart,
                        userTz
                    );
                }
                else
                {
                    searchStartDate = anchorDate;
                    searchDays = 7;
                    minimumStartUtc =
                        nowUtc > entity.StartUtc ? nowUtc : entity.StartUtc.AddMinutes(15);
                }

                if (entity.HabitId.HasValue)
                {
                    var searchEndDate = searchStartDate.AddDays(searchDays - 1);
                    var occupiedDates = await dbContext
                        .ScheduledBlocks.AsNoTracking()
                        .Where(b =>
                            b.UserId == userId
                            && b.Id != entity.Id
                            && b.HabitId == entity.HabitId.Value
                            && b.LocalDate >= searchStartDate
                            && b.LocalDate <= searchEndDate
                            && b.Status != ScheduledBlockStatus.Completed
                            && b.Status != ScheduledBlockStatus.Skipped
                        )
                        .Select(b => b.LocalDate)
                        .ToListAsync(cancellationToken);

                    if (occupiedDates.Count > 0)
                    {
                        var occupiedSet = occupiedDates.ToHashSet();
                        isDateAllowed = d => !occupiedSet.Contains(d);
                    }
                }
            }

            var nextSlot = await FindNextSlotForBlockAsync(
                userId,
                entity,
                searchStartDate,
                searchDays,
                durationMins,
                userTz,
                activeStart,
                activeEnd,
                minimumStartUtc,
                preferredWindows,
                isDateAllowed,
                cancellationToken
            );

            if (!nextSlot.HasValue)
            {
                if (effectiveScope == RescheduleBlockScope.LaterToday)
                {
                    throw new DomainValidationException(
                        "No open calendar slot remains today within your active hours. Try shrinking to Minimum Viable, picking a custom time, or planning a skip.",
                        "No open slot today"
                    );
                }

                throw new DomainValidationException(
                    "No open calendar slot was found across the next week.",
                    "No open slot found"
                );
            }

            entity.LocalDate = nextSlot.Value.LocalDate;
            entity.StartUtc = nextSlot.Value.StartUtc;
            entity.EndUtc = nextSlot.Value.EndUtc;
        }

        entity.HasConflict = false;
        entity.ConflictReason = null;
        entity.Status = string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId)
            ? ScheduledBlockStatus.Confirmed
            : ScheduledBlockStatus.Synced;

        if (!string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId))
        {
            await TrySyncUpdatedBlockToGoogleAsync(userId, entity, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateConflictsAsync(userId, notifyUser: false, cancellationToken);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { entity.Id, Action = "Reschedule" },
            cancellationToken
        );

        return await GetBlockDtoAsync(entity.Id, cancellationToken);
    }

    public async Task<OverdueBlockReminderPassResultDto> RunOverdueBlockReminderPassAsync(
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    )
    {
        var nowUtc = utcNow ?? DateTimeOffset.UtcNow;

        var prefsByUser = await dbContext
            .UserCoachPreferences.AsNoTracking()
            .Where(p => p.EnableOverdueBlockReminders)
            .Select(p => new
            {
                p.UserId,
                p.TimeZoneId,
                p.OverdueBlockGraceMinutes,
                p.QuietHoursStartLocal,
                p.QuietHoursEndLocal,
            })
            .ToDictionaryAsync(p => p.UserId, cancellationToken);

        if (prefsByUser.Count == 0)
        {
            return new OverdueBlockReminderPassResultDto(0, 0, 0, 0);
        }

        var enabledUserIds = prefsByUser.Keys.ToList();
        var earliestEndUtc = nowUtc.AddHours(-12);
        var latestEndUtc = nowUtc.AddMinutes(-5);

        var candidateBlocks = await dbContext
            .ScheduledBlocks.Include(b => b.Habit)
            .Include(b => b.RoutineStack)
            .Include(b => b.GoalMilestone)
            .Where(b =>
                enabledUserIds.Contains(b.UserId)
                && (
                    b.Status == ScheduledBlockStatus.Confirmed
                    || b.Status == ScheduledBlockStatus.Synced
                    || b.Status == ScheduledBlockStatus.ConflictDetected
                )
                && b.EndUtc >= earliestEndUtc
                && b.EndUtc <= latestEndUtc
            )
            .OrderBy(b => b.EndUtc)
            .ToListAsync(cancellationToken);

        var usersEvaluated = prefsByUser.Count;
        var overdueBlocksFound = 0;
        var blocksAutoReconciled = 0;
        var remindersSent = 0;

        foreach (var group in candidateBlocks.GroupBy(b => b.UserId))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var userId = group.Key;
            var pref = prefsByUser[userId];
            var graceMinutes = Math.Clamp(pref.OverdueBlockGraceMinutes, 5, 240);
            var graceCutoffUtc = nowUtc.AddMinutes(-graceMinutes);

            var userBlocks = group.Where(b => b.EndUtc <= graceCutoffUtc).ToList();
            if (userBlocks.Count == 0)
            {
                continue;
            }

            try
            {
                var localDates = userBlocks.Select(b => b.LocalDate).Distinct().ToList();
                var userBlockHabitIds = userBlocks
                    .Where(b => b.HabitId.HasValue)
                    .Select(b => b.HabitId!.Value)
                    .Distinct()
                    .ToList();
                var sharedCompletionIds =
                    userBlockHabitIds.Count == 0
                        ? new HashSet<Guid>()
                        : (
                            await dbContext
                                .Habits.AsNoTracking()
                                .Where(h =>
                                    userBlockHabitIds.Contains(h.Id)
                                    && h.SharingMode == HabitSharingMode.SharedCompletion
                                )
                                .Select(h => h.Id)
                                .ToListAsync(cancellationToken)
                        ).ToHashSet();

                var userLogs = await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        (l.UserId == userId || sharedCompletionIds.Contains(l.HabitId))
                        && localDates.Contains(l.LocalDate)
                        && (
                            l.Status == HabitLogStatus.Full
                            || l.Status == HabitLogStatus.MinimumViable
                            || l.Status == HabitLogStatus.PlannedSkip
                        )
                    )
                    .Select(l => new
                    {
                        l.HabitId,
                        l.LocalDate,
                        l.Status,
                    })
                    .ToListAsync(cancellationToken);

                var logByHabitDate = userLogs
                    .GroupBy(l => (l.HabitId, l.LocalDate))
                    .ToDictionary(g => g.Key, g => g.First().Status);

                var routineHabitsById = await LoadRoutineHabitsMapAsync(
                    userId,
                    userBlocks
                        .Where(b => b.RoutineStackId.HasValue)
                        .Select(b => b.RoutineStackId!.Value),
                    cancellationToken
                );

                var minLocalDate = localDates.Min();
                var maxLocalDate = localDates.Max();
                var userVacations = await dbContext
                    .VacationPasses.AsNoTracking()
                    .Include(v => v.Habits)
                    .Where(v =>
                        v.UserId == userId
                        && v.StartDate <= maxLocalDate
                        && v.EndDate >= minLocalDate
                    )
                    .ToListAsync(cancellationToken);

                var reconciledForUser = 0;
                var userTz = CoachServiceHelpers.ResolveTimeZone(pref.TimeZoneId);
                var localTime = TimeOnly.FromDateTime(
                    TimeZoneInfo.ConvertTime(nowUtc, userTz).DateTime
                );
                var inQuietHours = CoachNudgeEvaluator.IsWithinQuietHours(
                    localTime,
                    pref.QuietHoursStartLocal,
                    pref.QuietHoursEndLocal
                );

                var pendingReminderBlocks = new List<ScheduledBlock>();
                foreach (var block in userBlocks)
                {
                    if (
                        CoachServiceHelpers.IsBlockPausedByVacation(
                            block.HabitId,
                            block.RoutineStackId,
                            block.LocalDate,
                            userVacations,
                            routineHabitsById
                        )
                    )
                    {
                        block.Status = ScheduledBlockStatus.Skipped;
                        block.HasConflict = false;
                        block.ConflictReason = null;
                        reconciledForUser++;
                        blocksAutoReconciled++;
                        continue;
                    }

                    if (
                        block.HabitId.HasValue
                        && logByHabitDate.TryGetValue(
                            (block.HabitId.Value, block.LocalDate),
                            out var logStatus
                        )
                    )
                    {
                        block.Status =
                            logStatus == HabitLogStatus.PlannedSkip
                                ? ScheduledBlockStatus.Skipped
                                : ScheduledBlockStatus.Completed;
                        block.HasConflict = false;
                        block.ConflictReason = null;
                        reconciledForUser++;
                        blocksAutoReconciled++;
                        continue;
                    }

                    if (block.GoalMilestoneId.HasValue && block.GoalMilestone?.IsCompleted == true)
                    {
                        block.Status = ScheduledBlockStatus.Completed;
                        block.HasConflict = false;
                        block.ConflictReason = null;
                        reconciledForUser++;
                        blocksAutoReconciled++;
                        continue;
                    }

                    if (
                        block.RoutineStackId.HasValue
                        && routineHabitsById.TryGetValue(
                            block.RoutineStackId.Value,
                            out var stackHabits
                        )
                        && stackHabits.Count > 0
                    )
                    {
                        var scheduledMembers = stackHabits
                            .Where(h =>
                                AdherenceCalculator.IsScheduledOnDate(
                                    CoachServiceHelpers.ToScheduleSpec(h),
                                    block.LocalDate
                                )
                            )
                            .ToList();
                        var checkMembers =
                            scheduledMembers.Count > 0 ? scheduledMembers : stackHabits;

                        var allHandled = checkMembers.All(h =>
                            logByHabitDate.TryGetValue((h.Id, block.LocalDate), out _)
                            || CoachServiceHelpers.IsBlockPausedByVacation(
                                h.Id,
                                null,
                                block.LocalDate,
                                userVacations,
                                routineHabitsById
                            )
                        );
                        if (allHandled)
                        {
                            var anyPositive = checkMembers.Any(h =>
                                logByHabitDate.TryGetValue(
                                    (h.Id, block.LocalDate),
                                    out var memberStatus
                                )
                                && (
                                    memberStatus == HabitLogStatus.Full
                                    || memberStatus == HabitLogStatus.MinimumViable
                                )
                            );
                            block.Status = anyPositive
                                ? ScheduledBlockStatus.Completed
                                : ScheduledBlockStatus.Skipped;
                            block.HasConflict = false;
                            block.ConflictReason = null;
                            reconciledForUser++;
                            blocksAutoReconciled++;
                            continue;
                        }
                    }

                    pendingReminderBlocks.Add(block);
                }

                if (reconciledForUser > 0)
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await realtimeNotifier.NotifyUserAsync(
                        userId,
                        CoachRealtimeEvents.ScheduleUpdated,
                        new { Reason = "AutoReconciledOverdueBlocks" },
                        cancellationToken
                    );
                }

                foreach (var block in pendingReminderBlocks)
                {
                    overdueBlocksFound++;

                    if (block.Habit?.IsMutedForPush == true)
                    {
                        continue;
                    }

                    var isDaily = IsDailyBlock(block, routineHabitsById);
                    var localEndText = TimeZoneInfo
                        .ConvertTime(block.EndUtc, userTz)
                        .ToString("h:mm tt", CultureInfo.InvariantCulture);
                    var title = $"Did you finish \"{block.Title}\"?";
                    var body = isDaily
                        ? $"Ended at {localEndText}. Mark it complete or reschedule it for later today."
                        : $"Ended at {localEndText}. Mark it complete or reschedule it for later today or later this week.";
                    var actionUrl = $"/schedule?date={block.LocalDate:yyyy-MM-dd}&block={block.Id}";
                    var dedupKey =
                        $"coach-overdue-block-{block.Id:N}-{block.EndUtc.ToUnixTimeSeconds()}";

                    var created = await notificationService.NotifyAsync(
                        new CreateNotificationInput(
                            UserId: userId,
                            Type: NotificationType.TaskActivity,
                            Title: title,
                            Body: body,
                            ActionUrl: actionUrl,
                            DeduplicationKey: dedupKey,
                            BridgeToWebPush: !inQuietHours
                        ),
                        cancellationToken
                    );
                    if (created)
                    {
                        remindersSent++;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Overdue block reminder pass failed for user {UserId}.",
                    userId
                );
            }
        }

        return new OverdueBlockReminderPassResultDto(
            usersEvaluated,
            overdueBlocksFound,
            blocksAutoReconciled,
            remindersSent
        );
    }

    public async Task<IReadOnlyList<ScheduledBlockDto>> ListConflictsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var blocks = await dbContext
            .ScheduledBlocks.AsNoTracking()
            .Include(b => b.Habit)
                .ThenInclude(h => h!.Shares)
            .Include(b => b.Habit)
                .ThenInclude(h => h!.Goal)
                    .ThenInclude(g => g!.Shares)
            .Include(b => b.RoutineStack)
            .Include(b => b.GoalMilestone)
                .ThenInclude(m => m!.Goal)
                    .ThenInclude(g => g.Shares)
            .Where(b =>
                b.UserId == userId
                && b.HasConflict
                && b.Status != ScheduledBlockStatus.Skipped
                && b.Status != ScheduledBlockStatus.Completed
            )
            .OrderBy(b => b.StartUtc)
            .ToListAsync(cancellationToken);

        return await MapBlockDtosAsync(userId, blocks, cancellationToken);
    }

    public async Task<ScheduledBlockDto?> ResolveConflictAsync(
        Guid userId,
        Guid blockId,
        ResolveConflictRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext
            .ScheduledBlocks.Include(b => b.Habit)
                .ThenInclude(h => h!.Goal)
            .Include(b => b.RoutineStack)
            .Include(b => b.GoalMilestone)
                .ThenInclude(m => m!.Goal)
            .FirstOrDefaultAsync(b => b.Id == blockId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to resolve this conflict.");
        }

        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var userTz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);
        var activeStart = CoachServiceHelpers.ParseRequiredTime(
            prefs.ActiveDayStartLocal,
            nameof(prefs.ActiveDayStartLocal)
        );
        var activeEnd = CoachServiceHelpers.ParseRequiredTime(
            prefs.ActiveDayEndLocal,
            nameof(prefs.ActiveDayEndLocal)
        );

        switch (request.Action)
        {
            case ConflictResolutionAction.MoveToNextOpenSlot:
            {
                if (request.CustomStartUtc.HasValue && request.CustomEndUtc.HasValue)
                {
                    if (request.CustomEndUtc.Value <= request.CustomStartUtc.Value)
                    {
                        throw new DomainValidationException(
                            "End time must be after start time.",
                            "Invalid custom time"
                        );
                    }
                    entity.StartUtc = request.CustomStartUtc.Value.ToUniversalTime();
                    entity.EndUtc = request.CustomEndUtc.Value.ToUniversalTime();
                    entity.LocalDate = DateOnly.FromDateTime(
                        TimeZoneInfo.ConvertTime(entity.StartUtc, userTz).DateTime
                    );
                }
                else
                {
                    var durationMins = Math.Max(
                        5,
                        (int)Math.Round((entity.EndUtc - entity.StartUtc).TotalMinutes)
                    );
                    var nextSlot = await FindNextSlotForBlockAsync(
                        userId,
                        entity,
                        durationMins,
                        userTz,
                        activeStart,
                        activeEnd,
                        cancellationToken
                    );
                    if (!nextSlot.HasValue)
                    {
                        throw new DomainValidationException(
                            "No open calendar slot was found across the next 7 days.",
                            "No open slot found"
                        );
                    }

                    entity.LocalDate = nextSlot.Value.LocalDate;
                    entity.StartUtc = nextSlot.Value.StartUtc;
                    entity.EndUtc = nextSlot.Value.EndUtc;
                }

                entity.HasConflict = false;
                entity.ConflictReason = null;
                entity.Status = string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId)
                    ? ScheduledBlockStatus.Confirmed
                    : ScheduledBlockStatus.Synced;

                if (!string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId))
                {
                    await TrySyncUpdatedBlockToGoogleAsync(userId, entity, cancellationToken);
                }
                break;
            }

            case ConflictResolutionAction.SwitchToMinimumViable:
            {
                var currentMinutes = Math.Max(
                    5,
                    (int)Math.Round((entity.EndUtc - entity.StartUtc).TotalMinutes)
                );
                var shrunkMinutes = Math.Clamp(Math.Min(15, currentMinutes / 2), 5, 30);

                if (!string.IsNullOrWhiteSpace(entity.Habit?.MinimumViableTitle))
                {
                    entity.Title = entity.Habit.MinimumViableTitle;
                }
                else if (!entity.IsMinimumViable)
                {
                    entity.Title = $"{entity.Title} (Min Viable)";
                }

                entity.IsMinimumViable = true;
                entity.EndUtc = entity.StartUtc.AddMinutes(shrunkMinutes);

                // If shrunk slot still overlaps busy events, move shrunk slot to next open slot.
                var scopeContext = await LoadCalendarScopeContextAsync(userId, cancellationToken);
                var applicableKeys = await ResolveBlockApplicableKeysAsync(
                    userId,
                    entity,
                    scopeContext,
                    cancellationToken
                );
                var busyToday = await GetBusyForRangeAsync(
                    userId,
                    entity.Id,
                    entity.StartUtc.AddHours(-1),
                    entity.EndUtc.AddHours(1),
                    applicableKeys,
                    cancellationToken
                );
                if (
                    DeterministicScheduler.FindConflictReason(
                        entity.StartUtc,
                        entity.EndUtc,
                        busyToday
                    )
                    is not null
                )
                {
                    var nextSlot = await FindNextSlotForBlockAsync(
                        userId,
                        entity,
                        shrunkMinutes,
                        userTz,
                        activeStart,
                        activeEnd,
                        cancellationToken
                    );
                    if (nextSlot.HasValue)
                    {
                        entity.LocalDate = nextSlot.Value.LocalDate;
                        entity.StartUtc = nextSlot.Value.StartUtc;
                        entity.EndUtc = nextSlot.Value.EndUtc;
                    }
                }

                entity.HasConflict = false;
                entity.ConflictReason = null;
                entity.Status = string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId)
                    ? ScheduledBlockStatus.Confirmed
                    : ScheduledBlockStatus.Synced;

                if (!string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId))
                {
                    await TrySyncUpdatedBlockToGoogleAsync(userId, entity, cancellationToken);
                }
                break;
            }

            case ConflictResolutionAction.MarkPlannedSkip:
            {
                if (!string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId))
                {
                    await TryDeleteGoogleEventAsync(
                        userId,
                        entity.ExternalGoogleCalendarId,
                        entity.ExternalGoogleEventId,
                        cancellationToken
                    );
                }

                entity.Status = ScheduledBlockStatus.Skipped;
                entity.HasConflict = false;
                entity.ConflictReason = null;
                entity.IgnoredConflictEventKeysJson = null;
                entity.ExternalGoogleEventId = null;
                entity.ExternalGoogleCalendarId = null;

                if (entity.HabitId.HasValue)
                {
                    await habitService.RecordLogAsync(
                        userId,
                        entity.HabitId.Value,
                        new RecordHabitLogRequest(
                            LocalDate: entity.LocalDate,
                            Status: HabitLogStatus.PlannedSkip,
                            SlipReasonTags: [CoachSlipReasonTags.CalendarConflict],
                            Note: "Skipped due to calendar conflict via schedule rescue."
                        ),
                        cancellationToken
                    );
                }
                break;
            }

            case ConflictResolutionAction.IgnoreConflict:
            {
                var scopeContext = await LoadCalendarScopeContextAsync(userId, cancellationToken);
                var applicableKeys = await ResolveBlockApplicableKeysAsync(
                    userId,
                    entity,
                    scopeContext,
                    cancellationToken
                );

                var overlapping = await dbContext
                    .ExternalCalendarEvents.AsNoTracking()
                    .Where(e =>
                        e.UserId == userId
                        && e.StartUtc < entity.EndUtc
                        && e.EndUtc > entity.StartUtc
                        && e.BusyState != ExternalEventBusyState.Free
                        && !e.IsCoachOwned
                    )
                    .Select(e => new
                    {
                        e.SourceType,
                        e.ExternalCalendarId,
                        e.IcsSubscriptionId,
                        e.ExternalEventId,
                        e.Title,
                        e.StartUtc,
                    })
                    .ToListAsync(cancellationToken);

                var mergedIgnored = DeserializeStringList(entity.IgnoredConflictEventKeysJson);
                var seenIgnored = mergedIgnored.ToHashSet(StringComparer.Ordinal);

                foreach (var ev in overlapping)
                {
                    var sourceKey = CalendarSourceKey.ForEvent(
                        ev.SourceType,
                        ev.ExternalCalendarId,
                        ev.IcsSubscriptionId
                    );
                    if (!applicableKeys.Contains(sourceKey))
                    {
                        continue;
                    }

                    var instanceKey = CalendarSourceKey.ForEventInstance(
                        ev.SourceType,
                        ev.ExternalCalendarId,
                        ev.IcsSubscriptionId,
                        ev.ExternalEventId,
                        ev.Title,
                        ev.StartUtc
                    );
                    if (seenIgnored.Add(instanceKey))
                    {
                        mergedIgnored.Add(instanceKey);
                    }
                }

                entity.IgnoredConflictEventKeysJson = SerializeCappedStringList(
                    mergedIgnored,
                    maxJsonLength: 2000
                );
                entity.HasConflict = false;
                entity.ConflictReason = null;
                entity.Status = string.IsNullOrWhiteSpace(entity.ExternalGoogleEventId)
                    ? ScheduledBlockStatus.Confirmed
                    : ScheduledBlockStatus.Synced;
                break;
            }

            default:
                throw new DomainValidationException(
                    "Unsupported conflict resolution action.",
                    "Invalid action"
                );
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateConflictsAsync(userId, notifyUser: false, cancellationToken);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { entity.Id, Action = request.Action.ToString() },
            cancellationToken
        );

        return await GetBlockDtoAsync(entity.Id, cancellationToken);
    }

    public async Task<ScheduledBlockDto?> RestoreIgnoredConflictsAsync(
        Guid userId,
        Guid blockId,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.ScheduledBlocks.FirstOrDefaultAsync(
            b => b.Id == blockId,
            cancellationToken
        );
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to restore conflicts for this block."
            );
        }

        entity.IgnoredConflictEventKeysJson = null;
        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateConflictsAsync(userId, notifyUser: false, cancellationToken);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { entity.Id, Action = "RestoreIgnoredConflicts" },
            cancellationToken
        );

        return await GetBlockDtoAsync(entity.Id, cancellationToken);
    }

    public async Task<int> RecalculateConflictsAsync(
        Guid userId,
        bool notifyUser = true,
        CancellationToken cancellationToken = default
    )
    {
        var today = await preferencesService.GetUserLocalDateAsync(
            userId,
            DateTimeOffset.UtcNow,
            cancellationToken
        );

        var blocks = await dbContext
            .ScheduledBlocks.Include(b => b.Habit)
                .ThenInclude(h => h!.Goal)
            .Include(b => b.GoalMilestone)
                .ThenInclude(m => m!.Goal)
            .Where(b =>
                b.UserId == userId
                && b.LocalDate >= today.AddDays(-1)
                && b.Status != ScheduledBlockStatus.Skipped
                && b.Status != ScheduledBlockStatus.Completed
            )
            .OrderBy(b => b.StartUtc)
            .ToListAsync(cancellationToken);

        if (blocks.Count == 0)
        {
            return 0;
        }

        var scopeContext = await LoadCalendarScopeContextAsync(userId, cancellationToken);
        var routineHabitsById = await LoadRoutineHabitsMapAsync(
            userId,
            blocks.Where(b => b.RoutineStackId.HasValue).Select(b => b.RoutineStackId!.Value),
            cancellationToken
        );

        var minStart = blocks.Min(b => b.StartUtc).AddHours(-1);
        var maxEnd = blocks.Max(b => b.EndUtc).AddHours(1);

        var externalEvents = await dbContext
            .ExternalCalendarEvents.AsNoTracking()
            .Where(e =>
                e.UserId == userId
                && e.StartUtc < maxEnd
                && e.EndUtc > minStart
                && e.BusyState != ExternalEventBusyState.Free
                && !e.IsCoachOwned
            )
            .Select(e => new
            {
                e.SourceType,
                e.ExternalCalendarId,
                e.IcsSubscriptionId,
                e.ExternalEventId,
                e.StartUtc,
                e.EndUtc,
                e.Title,
            })
            .ToListAsync(cancellationToken);

        var scopedExternalBusy = externalEvents
            .Select(e => new ScheduleBusyInterval(
                e.StartUtc,
                e.EndUtc,
                e.Title,
                0,
                CalendarSourceKey.ForEvent(e.SourceType, e.ExternalCalendarId, e.IcsSubscriptionId),
                CalendarSourceKey.ForEventInstance(
                    e.SourceType,
                    e.ExternalCalendarId,
                    e.IcsSubscriptionId,
                    e.ExternalEventId,
                    e.Title,
                    e.StartUtc
                )
            ))
            .ToList();

        var minBlockDate = blocks.Min(b => b.LocalDate);
        var maxBlockDate = blocks.Max(b => b.LocalDate);
        var userVacations = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(v => v.Habits)
            .Where(v =>
                v.UserId == userId && v.StartDate <= maxBlockDate && v.EndDate >= minBlockDate
            )
            .ToListAsync(cancellationToken);

        var newlyConflicted = new List<ScheduledBlock>();
        var totalConflicted = 0;

        foreach (var block in blocks)
        {
            if (
                CoachServiceHelpers.IsBlockPausedByVacation(
                    block.HabitId,
                    block.RoutineStackId,
                    block.LocalDate,
                    userVacations,
                    routineHabitsById
                )
            )
            {
                if (block.HasConflict || block.Status == ScheduledBlockStatus.ConflictDetected)
                {
                    block.HasConflict = false;
                    block.ConflictReason = null;
                    block.Status = !string.IsNullOrWhiteSpace(block.ExternalGoogleEventId)
                        ? ScheduledBlockStatus.Synced
                        : ScheduledBlockStatus.Confirmed;
                }
                continue;
            }

            var applicableKeys = ResolveBlockApplicableKeysFromLoaded(
                block,
                scopeContext.DefaultSourceKeys,
                routineHabitsById
            );
            var ignoredKeys = DeserializeStringList(block.IgnoredConflictEventKeysJson)
                .ToHashSet(StringComparer.Ordinal);
            var matchingExternalBusy = scopedExternalBusy
                .Where(e =>
                    (e.CalendarSourceKey is null || applicableKeys.Contains(e.CalendarSourceKey))
                    && (e.EventInstanceKey is null || !ignoredKeys.Contains(e.EventInstanceKey))
                )
                .ToList();

            var reason = DeterministicScheduler.FindConflictReason(
                block.StartUtc,
                block.EndUtc,
                matchingExternalBusy
            );

            if (reason is not null)
            {
                totalConflicted++;
                if (!block.HasConflict || block.Status != ScheduledBlockStatus.ConflictDetected)
                {
                    newlyConflicted.Add(block);
                }

                block.HasConflict = true;
                block.ConflictReason = reason;
                block.Status = ScheduledBlockStatus.ConflictDetected;
            }
            else if (block.HasConflict || block.Status == ScheduledBlockStatus.ConflictDetected)
            {
                block.HasConflict = false;
                block.ConflictReason = null;
                block.Status = !string.IsNullOrWhiteSpace(block.ExternalGoogleEventId)
                    ? ScheduledBlockStatus.Synced
                    : ScheduledBlockStatus.Confirmed;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (newlyConflicted.Count > 0 && notifyUser)
        {
            await realtimeNotifier.NotifyUserAsync(
                userId,
                CoachRealtimeEvents.ConflictDetected,
                new
                {
                    Count = newlyConflicted.Count,
                    Blocks = newlyConflicted.Select(b => new
                    {
                        b.Id,
                        b.Title,
                        b.ConflictReason,
                    }),
                },
                cancellationToken
            );

            var prefs = await preferencesService.GetAsync(userId, cancellationToken);
            if (prefs.EnableCalendarConflictPush)
            {
                var first = newlyConflicted[0];
                await notificationService.NotifyAsync(
                    new CreateNotificationInput(
                        userId,
                        NotificationType.TaskActivity,
                        newlyConflicted.Count == 1
                            ? $"Calendar conflict: {first.Title}"
                            : $"{newlyConflicted.Count} Coach blocks need rescheduling",
                        first.ConflictReason
                            ?? "An external calendar event overlaps your planned habit block.",
                        ActionUrl: "/schedule",
                        DeduplicationKey: $"conflict:{first.Id}:{first.LocalDate:yyyyMMdd}",
                        BridgeToWebPush: true
                    ),
                    cancellationToken
                );
            }
        }

        return totalConflicted;
    }

    private async Task<DayScheduleDto> BuildScheduleDtoAsync(
        Guid userId,
        DateOnly startDate,
        DateOnly endDate,
        TimeZoneInfo userTz,
        string timeZoneId,
        IReadOnlyList<UnplacedScheduleItemDto> unplacedItems,
        CancellationToken cancellationToken,
        string? emptyProposalHint = null
    )
    {
        var rangeStartUtc = DeterministicScheduler.LocalToUtc(startDate, TimeOnly.MinValue, userTz);
        var rangeEndUtc = DeterministicScheduler.LocalToUtc(
            endDate.AddDays(1),
            TimeOnly.MinValue,
            userTz
        );

        var scopeContext = await LoadCalendarScopeContextAsync(userId, cancellationToken);
        var rawExternalEvents = await dbContext
            .ExternalCalendarEvents.AsNoTracking()
            .Where(e => e.UserId == userId && e.StartUtc < rangeEndUtc && e.EndUtc > rangeStartUtc)
            .OrderBy(e => e.StartUtc)
            .Select(e => new
            {
                e.Id,
                e.SourceType,
                e.SourceLabel,
                e.ExternalCalendarId,
                e.IcsSubscriptionId,
                e.Title,
                e.StartUtc,
                e.EndUtc,
                e.IsAllDay,
                e.BusyState,
                e.IsCoachOwned,
            })
            .ToListAsync(cancellationToken);

        var externalEvents = rawExternalEvents
            .Select(e =>
            {
                var sourceKey = CalendarSourceKey.ForEvent(
                    e.SourceType,
                    e.ExternalCalendarId,
                    e.IcsSubscriptionId
                );
                return new ExternalCalendarEventDto(
                    e.Id,
                    e.SourceType,
                    e.SourceLabel,
                    e.ExternalCalendarId,
                    e.Title,
                    e.StartUtc,
                    e.EndUtc,
                    e.IsAllDay,
                    e.BusyState,
                    e.IsCoachOwned,
                    sourceKey,
                    !e.IsCoachOwned && scopeContext.GoalOnlySourceKeys.Contains(sourceKey)
                );
            })
            .ToList();

        var blocks = await dbContext
            .ScheduledBlocks.AsNoTracking()
            .Include(b => b.Habit)
                .ThenInclude(h => h!.Shares)
            .Include(b => b.Habit)
                .ThenInclude(h => h!.Goal)
                    .ThenInclude(g => g!.Shares)
            .Include(b => b.RoutineStack)
            .Include(b => b.GoalMilestone)
                .ThenInclude(m => m!.Goal)
                    .ThenInclude(g => g.Shares)
            .Where(b => b.UserId == userId && b.LocalDate >= startDate && b.LocalDate <= endDate)
            .OrderBy(b => b.StartUtc)
            .ToListAsync(cancellationToken);

        var proposedRoutineIds = blocks
            .Where(b => b.Status == ScheduledBlockStatus.Proposed && b.RoutineStackId.HasValue)
            .Select(b => b.RoutineStackId!.Value)
            .Distinct()
            .ToList();

        if (blocks.Any(b => b.Status == ScheduledBlockStatus.Proposed))
        {
            var vacationPasses = await dbContext
                .VacationPasses.AsNoTracking()
                .Include(v => v.Habits)
                .Where(v => v.UserId == userId && v.StartDate <= endDate && v.EndDate >= startDate)
                .ToListAsync(cancellationToken);

            if (vacationPasses.Count > 0)
            {
                var routineHabitsById =
                    proposedRoutineIds.Count > 0
                        ? await LoadRoutineHabitsMapAsync(
                            userId,
                            proposedRoutineIds,
                            cancellationToken
                        )
                        : [];

                blocks = blocks
                    .Where(b =>
                        b.Status != ScheduledBlockStatus.Proposed
                        || !CoachServiceHelpers.IsBlockPausedByVacation(
                            b.HabitId,
                            b.RoutineStackId,
                            b.LocalDate,
                            vacationPasses,
                            routineHabitsById
                        )
                    )
                    .ToList();
            }
        }

        var blockDtos = await MapBlockDtosAsync(userId, blocks, cancellationToken);

        return new DayScheduleDto(
            startDate,
            endDate,
            timeZoneId,
            externalEvents,
            blockDtos,
            unplacedItems,
            blockDtos.Count(b => b.HasConflict),
            blockDtos.Count(b => b.Status == ScheduledBlockStatus.Proposed),
            emptyProposalHint
        );
    }

    private Task<(
        DateOnly LocalDate,
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc
    )?> FindNextSlotForBlockAsync(
        Guid userId,
        ScheduledBlock block,
        int durationMins,
        TimeZoneInfo userTz,
        TimeOnly activeStart,
        TimeOnly activeEnd,
        CancellationToken cancellationToken
    )
    {
        var minimumStart =
            block.StartUtc > DateTimeOffset.UtcNow
                ? block.StartUtc.AddMinutes(15)
                : DateTimeOffset.UtcNow;

        return FindNextSlotForBlockAsync(
            userId,
            block,
            block.LocalDate,
            7,
            durationMins,
            userTz,
            activeStart,
            activeEnd,
            minimumStart,
            preferredWindows: null,
            isDateAllowed: null,
            cancellationToken
        );
    }

    private async Task<(
        DateOnly LocalDate,
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc
    )?> FindNextSlotForBlockAsync(
        Guid userId,
        ScheduledBlock block,
        DateOnly searchStartDate,
        int searchDays,
        int durationMins,
        TimeZoneInfo userTz,
        TimeOnly activeStart,
        TimeOnly activeEnd,
        DateTimeOffset minimumStartUtc,
        IReadOnlyList<ScheduleTimeWindow>? preferredWindows,
        Func<DateOnly, bool>? isDateAllowed,
        CancellationToken cancellationToken
    )
    {
        var clampedDays = Math.Max(1, searchDays);
        var windowEnd = DeterministicScheduler.LocalToUtc(
            searchStartDate.AddDays(clampedDays + 1),
            TimeOnly.MinValue,
            userTz
        );
        var windowStart = DeterministicScheduler.LocalToUtc(
            searchStartDate,
            TimeOnly.MinValue,
            userTz
        );

        var scopeContext = await LoadCalendarScopeContextAsync(userId, cancellationToken);
        var applicableKeys = await ResolveBlockApplicableKeysAsync(
            userId,
            block,
            scopeContext,
            cancellationToken
        );
        var allBusy = await GetBusyForRangeAsync(
            userId,
            block.Id,
            windowStart,
            windowEnd,
            applicableKeys,
            cancellationToken
        );

        return DeterministicScheduler.FindNextOpenSlotAcrossDays(
            searchStartDate,
            clampedDays,
            userTz,
            activeStart,
            activeEnd,
            durationMins,
            block.BufferMinutes,
            minimumStartUtc,
            date =>
            {
                var ds = DeterministicScheduler.LocalToUtc(date, TimeOnly.MinValue, userTz);
                var de = DeterministicScheduler.LocalToUtc(
                    date.AddDays(1),
                    TimeOnly.MinValue,
                    userTz
                );
                return allBusy.Where(b => b.StartUtc < de && b.EndUtc > ds).ToList();
            },
            preferredWindows,
            isDateAllowed
        );
    }

    private static List<ScheduleTimeWindow>? BuildPreferredWindowsForBlock(ScheduledBlock block)
    {
        if (block.Habit is not null)
        {
            var list = CoachServiceHelpers
                .ResolvePreferredWindows(block.Habit)
                .Select(w =>
                {
                    var start = ParseTimeOrNull(w.StartLocal);
                    return start.HasValue
                        ? new ScheduleTimeWindow(start.Value, ParseTimeOrNull(w.EndLocal))
                        : null;
                })
                .Where(w => w is not null)
                .Select(w => w!)
                .ToList();
            return list.Count > 0 ? list : null;
        }

        if (block.RoutineStack is not null)
        {
            var start = ParseTimeOrNull(block.RoutineStack.PreferredWindowStartLocal);
            if (start.HasValue)
            {
                return
                [
                    new ScheduleTimeWindow(
                        start.Value,
                        ParseTimeOrNull(block.RoutineStack.PreferredWindowEndLocal)
                    ),
                ];
            }
        }

        return null;
    }

    private static bool IsDailyBlock(
        ScheduledBlock block,
        Dictionary<Guid, List<Habit>> routineHabitsById
    )
    {
        if (block.Habit is not null)
        {
            return block.Habit.CadenceType == HabitCadenceType.Daily;
        }

        if (
            block.RoutineStackId.HasValue
            && routineHabitsById.TryGetValue(block.RoutineStackId.Value, out var stackHabits)
            && stackHabits.Count > 0
        )
        {
            return stackHabits.All(h => h.CadenceType == HabitCadenceType.Daily);
        }

        return false;
    }

    private async Task<List<ScheduleBusyInterval>> GetBusyForRangeAsync(
        Guid userId,
        Guid excludeBlockId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        IReadOnlySet<string> applicableCalendarSourceKeys,
        CancellationToken cancellationToken
    )
    {
        var extRaw = await dbContext
            .ExternalCalendarEvents.AsNoTracking()
            .Where(e =>
                e.UserId == userId
                && e.StartUtc < endUtc
                && e.EndUtc > startUtc
                && e.BusyState != ExternalEventBusyState.Free
                && !e.IsCoachOwned
            )
            .Select(e => new
            {
                e.SourceType,
                e.ExternalCalendarId,
                e.IcsSubscriptionId,
                e.StartUtc,
                e.EndUtc,
                e.Title,
            })
            .ToListAsync(cancellationToken);

        var ext = extRaw
            .Select(e => new
            {
                SourceKey = CalendarSourceKey.ForEvent(
                    e.SourceType,
                    e.ExternalCalendarId,
                    e.IcsSubscriptionId
                ),
                Interval = new ScheduleBusyInterval(e.StartUtc, e.EndUtc, e.Title, 0),
            })
            .Where(x => applicableCalendarSourceKeys.Contains(x.SourceKey))
            .Select(x => x.Interval)
            .ToList();

        var blocks = await dbContext
            .ScheduledBlocks.AsNoTracking()
            .Where(b =>
                b.UserId == userId
                && b.Id != excludeBlockId
                && b.StartUtc < endUtc
                && b.EndUtc > startUtc
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .Select(b => new ScheduleBusyInterval(b.StartUtc, b.EndUtc, b.Title, b.BufferMinutes))
            .ToListAsync(cancellationToken);

        return ext.Concat(blocks).ToList();
    }

    private static List<ScheduleCandidate> BuildCandidatesForDate(
        Guid userId,
        DateOnly date,
        DateOnly today,
        List<Habit> habits,
        List<RoutineStack> routines,
        List<GoalMilestone> milestones,
        List<VacationPass> vacations,
        List<HabitLog> logs,
        List<ScheduledBlock> existingDayBlocks,
        IReadOnlySet<string> defaultSourceKeys,
        Dictionary<(Guid HabitId, DateOnly WeekMonday), HashSet<DateOnly>> timesPerWeekCovered,
        HashSet<Guid> scheduledMilestoneIds,
        Dictionary<Guid, List<Guid>> routineDueHabitIdsForDate
    )
    {
        var candidates = new List<ScheduleCandidate>();
        var coveredHabitIds = existingDayBlocks
            .Where(b => b.HabitId.HasValue)
            .Select(b => b.HabitId!.Value)
            .ToHashSet();
        var coveredRoutineIds = existingDayBlocks
            .Where(b => b.RoutineStackId.HasValue)
            .Select(b => b.RoutineStackId!.Value)
            .ToHashSet();
        var coveredMilestoneIds = existingDayBlocks
            .Where(b => b.GoalMilestoneId.HasValue)
            .Select(b => b.GoalMilestoneId!.Value)
            .ToHashSet();

        // 1. Single-block RoutineStacks whose scheduled member habits fit
        foreach (var routine in routines)
        {
            if (coveredRoutineIds.Contains(routine.Id))
            {
                continue;
            }

            var routineHabits = habits
                .Where(h =>
                    h.RoutineStackId == routine.Id && h.CadenceType != HabitCadenceType.Unscheduled
                )
                .ToList();
            if (routineHabits.Count == 0)
            {
                continue;
            }

            var dueMembers = routineHabits
                .Where(h =>
                    IsHabitSchedulableOnDate(h, date, today, vacations, logs, timesPerWeekCovered)
                )
                .ToList();
            if (dueMembers.Count == 0)
            {
                continue;
            }

            routineDueHabitIdsForDate[routine.Id] = dueMembers.Select(mh => mh.Id).ToList();

            var totalMins = Math.Max(10, dueMembers.Sum(h => h.EstimatedMinutes ?? 15));
            var minBuffer = dueMembers.Max(h => h.BufferMinutes);
            var routineKeys = ResolveEffectiveCalendarKeysForHabits(
                userId,
                dueMembers,
                defaultSourceKeys
            );
            candidates.Add(
                new ScheduleCandidate(
                    "Routine",
                    routine.Id,
                    null,
                    routine.Id,
                    null,
                    routine.Name,
                    totalMins,
                    minBuffer,
                    ParseTimeOrNull(routine.PreferredWindowStartLocal),
                    ParseTimeOrNull(routine.PreferredWindowEndLocal),
                    PriorityRank: 1,
                    ApplicableCalendarSourceKeys: routineKeys
                )
            );
            foreach (var mh in dueMembers)
            {
                coveredHabitIds.Add(mh.Id);
            }
        }

        // 2. Standalone AutoScheduleEnabled habits
        foreach (var habit in habits)
        {
            if (!habit.AutoScheduleEnabled || coveredHabitIds.Contains(habit.Id))
            {
                continue;
            }
            if (!IsHabitSchedulableOnDate(habit, date, today, vacations, logs, timesPerWeekCovered))
            {
                continue;
            }

            var habitWindows = CoachServiceHelpers
                .ResolvePreferredWindows(habit)
                .Select(w =>
                {
                    var start = ParseTimeOrNull(w.StartLocal);
                    return start.HasValue
                        ? new ScheduleTimeWindow(start.Value, ParseTimeOrNull(w.EndLocal))
                        : null;
                })
                .Where(w => w is not null)
                .Select(w => w!)
                .ToList();

            candidates.Add(
                new ScheduleCandidate(
                    "Habit",
                    habit.Id,
                    habit.Id,
                    null,
                    null,
                    habit.Title,
                    habit.EstimatedMinutes ?? 20,
                    habit.BufferMinutes,
                    ParseTimeOrNull(habit.PreferredWindowStartLocal),
                    ParseTimeOrNull(habit.PreferredWindowEndLocal),
                    PriorityRank: 2,
                    PreferredWindows: habitWindows,
                    ApplicableCalendarSourceKeys: ResolveEffectiveCalendarKeys(
                        userId,
                        habit,
                        defaultSourceKeys
                    )
                )
            );
        }

        // 3. Due Goal Milestones
        foreach (var ms in milestones)
        {
            if (
                scheduledMilestoneIds.Contains(ms.Id)
                || coveredMilestoneIds.Contains(ms.Id)
                || ms.DueDate is null
                || (ms.DueDate > date)
                || (date != today && ms.DueDate != date)
            )
            {
                continue;
            }

            candidates.Add(
                new ScheduleCandidate(
                    "Milestone",
                    ms.Id,
                    null,
                    null,
                    ms.Id,
                    $"{ms.Goal.Title}: {ms.Title}",
                    ms.EstimatedMinutes ?? 30,
                    5,
                    null,
                    null,
                    PriorityRank: 3,
                    ApplicableCalendarSourceKeys: ResolveEffectiveCalendarKeys(
                        userId,
                        ms.Goal,
                        defaultSourceKeys
                    )
                )
            );
        }

        return candidates;
    }

    private static bool IsHabitSchedulableOnDate(
        Habit habit,
        DateOnly date,
        DateOnly today,
        List<VacationPass> vacations,
        List<HabitLog> logs,
        Dictionary<(Guid HabitId, DateOnly WeekMonday), HashSet<DateOnly>> timesPerWeekCovered
    )
    {
        if (habit.CadenceType == HabitCadenceType.Unscheduled)
        {
            return false;
        }

        var spec = CoachServiceHelpers.ToScheduleSpec(habit);
        if (!AdherenceCalculator.IsScheduledOnDate(spec, date))
        {
            return false;
        }

        var habitVacations = vacations
            .Where(v => v.AppliesToAllHabits || v.Habits.Any(vh => vh.HabitId == habit.Id))
            .Select(v => new VacationWindow(v.StartDate, v.EndDate))
            .ToList();
        if (AdherenceCalculator.IsOnVacation(date, habitVacations))
        {
            return false;
        }

        // If already logged completed on today/date, no need to propose a slot
        var existingLog = logs.FirstOrDefault(l => l.HabitId == habit.Id && l.LocalDate == date);
        if (
            existingLog is not null
            && existingLog.Status
                is HabitLogStatus.Full
                    or HabitLogStatus.MinimumViable
                    or HabitLogStatus.PlannedSkip
        )
        {
            return false;
        }

        if (habit.CadenceType == HabitCadenceType.TimesPerWeek)
        {
            var target = Math.Clamp(habit.TimesPerWeekTarget ?? 3, 1, 7);
            var weekMonday = AdherenceCalculator.GetMondayOfWeek(date);
            if (
                timesPerWeekCovered.TryGetValue((habit.Id, weekMonday), out var coveredDates)
                && !coveredDates.Contains(date)
                && coveredDates.Count >= target
            )
            {
                return false;
            }
        }

        return date >= today;
    }

    private async Task ValidateBlockLinksAsync(
        Guid userId,
        CreateOrUpdateBlockRequest request,
        CancellationToken cancellationToken
    )
    {
        if (request.HabitId.HasValue)
        {
            var canUseHabit = await dbContext
                .Habits.AsNoTracking()
                .AnyAsync(
                    h =>
                        h.Id == request.HabitId.Value
                        && (
                            h.UserId == userId
                            || h.Shares.Any(s =>
                                s.UserId == userId
                                && s.Status == ShareStatus.Accepted
                                && s.Role == ShareRole.Collaborator
                            )
                        ),
                    cancellationToken
                );
            if (!canUseHabit)
            {
                throw new ForbiddenException("Referenced habit does not belong to you.");
            }
        }

        if (request.RoutineStackId.HasValue)
        {
            var ownsRoutine = await dbContext
                .RoutineStacks.AsNoTracking()
                .AnyAsync(
                    r => r.Id == request.RoutineStackId.Value && r.UserId == userId,
                    cancellationToken
                );
            if (!ownsRoutine)
            {
                throw new ForbiddenException("Referenced routine stack does not belong to you.");
            }
        }

        if (request.GoalMilestoneId.HasValue)
        {
            var canUseMs = await dbContext
                .GoalMilestones.AsNoTracking()
                .Include(m => m.Goal)
                .AnyAsync(
                    m =>
                        m.Id == request.GoalMilestoneId.Value
                        && (
                            m.Goal.UserId == userId
                            || m.Goal.Shares.Any(s =>
                                s.UserId == userId
                                && s.Status == ShareStatus.Accepted
                                && s.Role == ShareRole.Collaborator
                            )
                        ),
                    cancellationToken
                );
            if (!canUseMs)
            {
                throw new ForbiddenException("Referenced milestone does not belong to you.");
            }
        }
    }

    private async Task TrySyncUpdatedBlockToGoogleAsync(
        Guid userId,
        ScheduledBlock block,
        CancellationToken cancellationToken
    )
    {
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

        string token;
        try
        {
            token = await EnsureValidAccessTokenAsync(conn, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(
                ex,
                "Failed refreshing Google OAuth access token for user {UserId}.",
                userId
            );
            throw;
        }
        var specsByBlockId = await BlockCalendarReminderLoader.ResolveSyncSpecsForBlocksAsync(
            dbContext,
            userId,
            conn,
            [block],
            cancellationToken
        );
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
            !string.IsNullOrWhiteSpace(block.ExternalGoogleEventId)
            && !string.Equals(currentCalId, spec.TargetCalendarId, StringComparison.Ordinal)
        )
        {
            var oldEventId = block.ExternalGoogleEventId;
            var newEventId = await googleClient.UpsertCoachEventAsync(
                token,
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
                    token,
                    currentCalId,
                    oldEventId,
                    cancellationToken
                );
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Failed deleting old Google event {EventId} from calendar {CalendarId} after migrating block {BlockId}",
                    oldEventId,
                    currentCalId,
                    block.Id
                );
            }
        }
        else
        {
            var eventId = await googleClient.UpsertCoachEventAsync(
                token,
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

    private async Task TryDeleteGoogleEventAsync(
        Guid userId,
        string? externalGoogleCalendarId,
        string externalGoogleEventId,
        CancellationToken cancellationToken
    )
    {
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

        var targetCalendarId = !string.IsNullOrWhiteSpace(externalGoogleCalendarId)
            ? externalGoogleCalendarId
            : conn.CoachCalendarId;

        try
        {
            var token = await EnsureValidAccessTokenAsync(conn, cancellationToken);
            await googleClient.DeleteCoachEventAsync(
                token,
                targetCalendarId,
                externalGoogleEventId,
                cancellationToken
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(
                ex,
                "Failed deleting Google event {EventId} from calendar {CalendarId} for user {UserId}.",
                externalGoogleEventId,
                targetCalendarId,
                userId
            );
            conn.LastError = $"Google event cleanup warning: {ex.Message}";
        }
    }

    private async Task<string> EnsureValidAccessTokenAsync(
        CalendarConnection conn,
        CancellationToken cancellationToken
    )
    {
        var access = secretProtector.Unprotect(conn.EncryptedAccessToken!);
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

        return access;
    }

    private async Task<ScheduledBlockDto> GetBlockDtoAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await dbContext
            .ScheduledBlocks.AsNoTracking()
            .Include(b => b.Habit)
                .ThenInclude(h => h!.Shares)
            .Include(b => b.Habit)
                .ThenInclude(h => h!.Goal)
                    .ThenInclude(g => g!.Shares)
            .Include(b => b.RoutineStack)
            .Include(b => b.GoalMilestone)
                .ThenInclude(m => m!.Goal)
                    .ThenInclude(g => g.Shares)
            .FirstAsync(b => b.Id == id, cancellationToken);

        var mapped = await MapBlockDtosAsync(entity.UserId, [entity], cancellationToken);
        return mapped[0];
    }

    private static void ValidateBlockTiming(
        string title,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc
    )
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException("Block title is required.", "Invalid block");
        }

        if (endUtc <= startUtc)
        {
            throw new DomainValidationException(
                "Block end time must be after start time.",
                "Invalid time range"
            );
        }
    }

    private static TimeOnly? ParseTimeOrNull(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && TimeOnly.TryParse(raw, out var t) ? t : null;

    private sealed record CalendarScopeContext(
        HashSet<string> DefaultSourceKeys,
        HashSet<string> GoalOnlySourceKeys
    );

    private async Task<CalendarScopeContext> LoadCalendarScopeContextAsync(
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        var defaultKeys = new HashSet<string>(StringComparer.Ordinal);
        var goalOnlyKeys = new HashSet<string>(StringComparer.Ordinal);

        var conn = await dbContext
            .CalendarConnections.AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.UserId == userId && c.Provider == CalendarProvider.Google,
                cancellationToken
            );

        if (conn is not null)
        {
            var selected = DeserializeStringList(conn.SelectedReadCalendarIdsJson);
            var goalOnly = DeserializeStringList(conn.GoalOnlyCalendarIdsJson)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var calId in selected)
            {
                var key = CalendarSourceKey.ForGoogle(calId);
                if (goalOnly.Contains(calId))
                {
                    goalOnlyKeys.Add(key);
                }
                else
                {
                    defaultKeys.Add(key);
                }
            }

            if (!string.IsNullOrWhiteSpace(conn.CoachCalendarId))
            {
                defaultKeys.Add(CalendarSourceKey.ForGoogle(conn.CoachCalendarId));
            }
        }

        var icsSubs = await dbContext
            .IcsSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && s.IsEnabled)
            .Select(s => new { s.Id, s.IncludeInDefaultConflicts })
            .ToListAsync(cancellationToken);

        foreach (var sub in icsSubs)
        {
            var key = CalendarSourceKey.ForIcs(sub.Id);
            if (sub.IncludeInDefaultConflicts)
            {
                defaultKeys.Add(key);
            }
            else
            {
                goalOnlyKeys.Add(key);
            }
        }

        return new CalendarScopeContext(defaultKeys, goalOnlyKeys);
    }

    private async Task<Dictionary<Guid, List<Habit>>> LoadRoutineHabitsMapAsync(
        Guid userId,
        IEnumerable<Guid> routineIds,
        CancellationToken cancellationToken
    )
    {
        var idList = routineIds.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        var habits = await dbContext
            .Habits.AsNoTracking()
            .Include(h => h.Goal)
            .Where(h =>
                h.UserId == userId
                && h.RoutineStackId != null
                && idList.Contains(h.RoutineStackId.Value)
                && !h.IsArchived
            )
            .ToListAsync(cancellationToken);

        var map = new Dictionary<Guid, List<Habit>>();
        foreach (var h in habits)
        {
            if (h.RoutineStackId is null)
            {
                continue;
            }
            if (!map.TryGetValue(h.RoutineStackId.Value, out var list))
            {
                list = [];
                map[h.RoutineStackId.Value] = list;
            }
            list.Add(h);
        }

        return map;
    }

    private async Task<IReadOnlySet<string>> ResolveBlockApplicableKeysAsync(
        Guid userId,
        ScheduledBlock block,
        CalendarScopeContext scopeContext,
        CancellationToken cancellationToken
    )
    {
        Dictionary<Guid, List<Habit>> routineHabitsById = block.RoutineStackId.HasValue
            ? await LoadRoutineHabitsMapAsync(
                userId,
                [block.RoutineStackId.Value],
                cancellationToken
            )
            : [];
        return ResolveBlockApplicableKeysFromLoaded(
            block,
            scopeContext.DefaultSourceKeys,
            routineHabitsById
        );
    }

    private static IReadOnlySet<string> ResolveBlockApplicableKeysFromLoaded(
        ScheduledBlock block,
        IReadOnlySet<string> defaultSourceKeys,
        Dictionary<Guid, List<Habit>> routineHabitsById
    )
    {
        if (block.Habit is not null)
        {
            return ResolveEffectiveCalendarKeys(block.UserId, block.Habit, defaultSourceKeys);
        }

        if (block.GoalMilestone?.Goal is not null)
        {
            return ResolveEffectiveCalendarKeys(
                block.UserId,
                block.GoalMilestone.Goal,
                defaultSourceKeys
            );
        }

        if (
            block.RoutineStackId.HasValue
            && routineHabitsById.TryGetValue(block.RoutineStackId.Value, out var routineHabits)
            && routineHabits.Count > 0
        )
        {
            return ResolveEffectiveCalendarKeysForHabits(
                block.UserId,
                routineHabits,
                defaultSourceKeys
            );
        }

        return defaultSourceKeys;
    }

    private static HashSet<string> ResolveEffectiveCalendarKeys(
        Guid userId,
        Habit? habit,
        IReadOnlySet<string> defaultSourceKeys
    )
    {
        if (
            habit is not null
            && habit.UserId == userId
            && habit.CalendarConflictMode is { } habitMode
        )
        {
            return ResolveScopeKeys(habitMode, habit.ConflictCalendarIdsJson, defaultSourceKeys);
        }

        return ResolveEffectiveCalendarKeys(userId, habit?.Goal, defaultSourceKeys);
    }

    private static HashSet<string> ResolveEffectiveCalendarKeys(
        Guid userId,
        Goal? goal,
        IReadOnlySet<string> defaultSourceKeys
    )
    {
        if (goal is null || goal.UserId != userId)
        {
            return new HashSet<string>(defaultSourceKeys, StringComparer.Ordinal);
        }

        return ResolveScopeKeys(
            goal.CalendarConflictMode,
            goal.ConflictCalendarIdsJson,
            defaultSourceKeys
        );
    }

    private static HashSet<string> ResolveScopeKeys(
        GoalCalendarScopeMode mode,
        string? conflictCalendarIdsJson,
        IReadOnlySet<string> defaultSourceKeys
    )
    {
        if (mode == GoalCalendarScopeMode.Default)
        {
            return new HashSet<string>(defaultSourceKeys, StringComparer.Ordinal);
        }

        var selected = DeserializeStringList(conflictCalendarIdsJson);
        if (mode == GoalCalendarScopeMode.CustomOnly)
        {
            return new HashSet<string>(selected, StringComparer.Ordinal);
        }

        var merged = new HashSet<string>(defaultSourceKeys, StringComparer.Ordinal);
        foreach (var key in selected)
        {
            merged.Add(key);
        }
        return merged;
    }

    private static HashSet<string> ResolveEffectiveCalendarKeysForHabits(
        Guid userId,
        IEnumerable<Habit> habits,
        IReadOnlySet<string> defaultSourceKeys
    )
    {
        var merged = new HashSet<string>(StringComparer.Ordinal);
        var any = false;
        foreach (var h in habits)
        {
            any = true;
            foreach (var key in ResolveEffectiveCalendarKeys(userId, h, defaultSourceKeys))
            {
                merged.Add(key);
            }
        }

        return any ? merged : new HashSet<string>(defaultSourceKeys, StringComparer.Ordinal);
    }

    private static List<string> DeserializeStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? SerializeCappedStringList(List<string> items, int maxJsonLength = 2000)
    {
        if (items.Count == 0)
        {
            return null;
        }

        var copy = items.ToList();
        var json = JsonSerializer.Serialize(copy);
        while (json.Length > maxJsonLength && copy.Count > 1)
        {
            copy.RemoveAt(0);
            json = JsonSerializer.Serialize(copy);
        }

        return json.Length <= maxJsonLength ? json : null;
    }

    private async Task<List<ScheduledBlockDto>> MapBlockDtosAsync(
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken
    )
    {
        if (blocks.Count == 0)
        {
            return [];
        }

        var conn = await dbContext
            .CalendarConnections.AsNoTracking()
            .Where(c => c.UserId == userId && c.Provider == CalendarProvider.Google)
            .Select(c => new { c.CoachCalendarId, c.AvailableCalendarsJson })
            .FirstOrDefaultAsync(cancellationToken);

        var calendarNames = new Dictionary<string, string>(StringComparer.Ordinal);
        if (conn is not null && !string.IsNullOrWhiteSpace(conn.AvailableCalendarsJson))
        {
            try
            {
                var items =
                    JsonSerializer.Deserialize<List<GoogleCalendarListItemDto>>(
                        conn.AvailableCalendarsJson
                    ) ?? [];
                foreach (var item in items)
                {
                    if (
                        !string.IsNullOrWhiteSpace(item.Id)
                        && !string.IsNullOrWhiteSpace(item.Summary)
                    )
                    {
                        calendarNames[item.Id] = item.Summary;
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed cached calendar list.
            }
        }

        var routineIds = blocks
            .Where(b => b.RoutineStackId.HasValue)
            .Select(b => b.RoutineStackId!.Value)
            .Distinct()
            .ToList();
        var routineTargetNames = new Dictionary<Guid, string?>();
        if (routineIds.Count > 0)
        {
            var routineHabits = await dbContext
                .Habits.AsNoTracking()
                .Include(h => h.Shares)
                .Include(h => h.Goal)
                    .ThenInclude(g => g!.Shares)
                .Where(h =>
                    h.UserId == userId
                    && !h.IsArchived
                    && h.RoutineStackId != null
                    && routineIds.Contains(h.RoutineStackId.Value)
                )
                .ToListAsync(cancellationToken);

            foreach (var group in routineHabits.GroupBy(h => h.RoutineStackId!.Value))
            {
                var defaultCoachCalId = conn?.CoachCalendarId ?? string.Empty;
                var distinctIds = group
                    .Select(h =>
                    {
                        var eff = BlockCalendarReminderLoader.ResolveEffectiveHabitTargetCalendarId(
                            h,
                            userId
                        );
                        return string.IsNullOrWhiteSpace(eff) ? defaultCoachCalId : eff;
                    })
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                if (
                    distinctIds.Count == 1
                    && !string.IsNullOrWhiteSpace(distinctIds[0])
                    && !string.Equals(distinctIds[0], defaultCoachCalId, StringComparison.Ordinal)
                )
                {
                    var name = group
                        .Select(h =>
                            BlockCalendarReminderLoader.ResolveEffectiveHabitTargetCalendarName(
                                h,
                                userId,
                                conn?.CoachCalendarId
                            )
                        )
                        .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                    routineTargetNames[group.Key] =
                        name ?? calendarNames.GetValueOrDefault(distinctIds[0]);
                }
            }
        }

        return blocks
            .Select(b =>
            {
                string? targetName;
                if (!string.IsNullOrWhiteSpace(b.ExternalGoogleCalendarId))
                {
                    if (
                        conn?.CoachCalendarId is not null
                        && string.Equals(
                            b.ExternalGoogleCalendarId,
                            conn.CoachCalendarId,
                            StringComparison.Ordinal
                        )
                    )
                    {
                        targetName = null;
                    }
                    else
                    {
                        targetName =
                            calendarNames.GetValueOrDefault(b.ExternalGoogleCalendarId)
                            ?? (
                                b.Habit is not null
                                    ? BlockCalendarReminderLoader.ResolveEffectiveHabitTargetCalendarName(
                                        b.Habit,
                                        userId,
                                        conn?.CoachCalendarId
                                    )
                                    : BlockCalendarReminderLoader.ResolveGoalTargetCalendarName(
                                        b.GoalMilestone?.Goal,
                                        userId
                                    )
                            );
                    }
                }
                else if (b.Habit is not null)
                {
                    targetName =
                        BlockCalendarReminderLoader.ResolveEffectiveHabitTargetCalendarName(
                            b.Habit,
                            userId,
                            conn?.CoachCalendarId
                        );
                }
                else if (b.GoalMilestone?.Goal is not null)
                {
                    targetName = BlockCalendarReminderLoader.ResolveGoalTargetCalendarName(
                        b.GoalMilestone.Goal,
                        userId
                    );
                }
                else if (b.RoutineStackId.HasValue)
                {
                    targetName = routineTargetNames.GetValueOrDefault(b.RoutineStackId.Value);
                }
                else
                {
                    targetName = null;
                }

                return MapBlockDto(b, targetName);
            })
            .ToList();
    }

    private static ScheduledBlockDto MapBlockDto(
        ScheduledBlock b,
        string? targetCalendarName = null
    ) =>
        new(
            b.Id,
            b.HabitId,
            b.Habit?.Title,
            b.RoutineStackId,
            b.RoutineStack?.Name,
            b.GoalMilestoneId,
            b.GoalMilestone?.Title,
            b.Title,
            b.Notes,
            b.LocalDate,
            b.StartUtc,
            b.EndUtc,
            Math.Max(1, (int)Math.Round((b.EndUtc - b.StartUtc).TotalMinutes)),
            b.BufferMinutes,
            b.Status,
            b.HasConflict,
            b.ConflictReason,
            b.ExternalGoogleEventId,
            b.IsMinimumViable,
            b.AiRationale,
            b.Habit?.CadenceType,
            DeserializeStringList(b.IgnoredConflictEventKeysJson).Count > 0,
            b.ExternalGoogleCalendarId,
            targetCalendarName
        );
}
