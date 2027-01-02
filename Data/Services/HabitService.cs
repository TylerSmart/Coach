using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class HabitService(
    AppDbContext dbContext,
    ICoachPreferencesService preferencesService,
    ICoachRealtimeNotifier realtimeNotifier,
    ICoachCalendarEventSyncer calendarEventSyncer
) : IHabitService
{
    private static readonly SemaphoreSlim[] LogStripeLocks = Enumerable
        .Range(0, 64)
        .Select(_ => new SemaphoreSlim(1, 1))
        .ToArray();

    private static SemaphoreSlim GetLogStripeLock(Guid habitId, Guid userId, DateOnly localDate)
    {
        var hash = HashCode.Combine(habitId, userId, localDate.DayNumber) & 0x7FFFFFFF;
        return LogStripeLocks[hash % LogStripeLocks.Length];
    }

    public async Task<IReadOnlyList<HabitDto>> GetHabitsAsync(
        Guid userId,
        bool includeArchived = false,
        Guid? lifeAreaId = null,
        Guid? goalId = null,
        HabitKind? kind = null,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default
    )
    {
        var today =
            referenceDate
            ?? await preferencesService.GetUserLocalDateAsync(
                userId,
                cancellationToken: cancellationToken
            );

        var query = dbContext
            .Habits.AsNoTracking()
            .Include(h => h.User)
            .Include(h => h.Goal)
                .ThenInclude(g => g!.Shares)
            .Include(h => h.LifeArea)
            .Include(h => h.RoutineStack)
            .Include(h => h.StackedAfterHabit)
            .Include(h => h.Shares)
                .ThenInclude(s => s.User)
            .Where(h =>
                h.UserId == userId
                || h.Shares.Any(s => s.UserId == userId && s.Status == ShareStatus.Accepted)
            );

        if (!includeArchived)
        {
            query = query.Where(h => h.UserId != userId || !h.IsArchived);
        }

        if (lifeAreaId.HasValue)
        {
            query = query.Where(h => h.UserId == userId && h.LifeAreaId == lifeAreaId.Value);
        }

        if (goalId.HasValue)
        {
            query = query.Where(h => h.GoalId == goalId.Value);
        }

        if (kind.HasValue)
        {
            query = query.Where(h => h.Kind == kind.Value);
        }

        var habits = await query
            .OrderBy(h => h.IsArchived)
            .ThenBy(h => h.RoutineStackId.HasValue ? 0 : 1)
            .ThenBy(h => h.RoutineOrder ?? int.MaxValue)
            .ThenBy(h => h.Title)
            .ToListAsync(cancellationToken);

        return await MapHabitsAsync(userId, habits, today, cancellationToken);
    }

    public async Task<HabitDto?> GetHabitByIdAsync(
        Guid userId,
        Guid habitId,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default
    )
    {
        var habit = await dbContext
            .Habits.AsNoTracking()
            .Include(h => h.User)
            .Include(h => h.Goal)
                .ThenInclude(g => g!.Shares)
            .Include(h => h.LifeArea)
            .Include(h => h.RoutineStack)
            .Include(h => h.StackedAfterHabit)
            .Include(h => h.Shares)
                .ThenInclude(s => s.User)
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);

        if (habit is null)
        {
            return null;
        }

        if (
            habit.UserId != userId
            && !habit.Shares.Any(s => s.UserId == userId && s.Status == ShareStatus.Accepted)
        )
        {
            throw new ForbiddenException("You do not have permission to access this habit.");
        }

        var today =
            referenceDate
            ?? await preferencesService.GetUserLocalDateAsync(
                userId,
                cancellationToken: cancellationToken
            );
        var mapped = await MapHabitsAsync(userId, [habit], today, cancellationToken);
        return mapped[0];
    }

    public async Task<HabitDto> CreateHabitAsync(
        Guid userId,
        UpsertHabitRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var today = await preferencesService.GetUserLocalDateAsync(
            userId,
            cancellationToken: cancellationToken
        );
        await ValidateUpsertAsync(userId, null, request, cancellationToken);
        var (targetCalendarId, targetCalendarName) =
            await calendarEventSyncer.ValidateAndResolveTargetCalendarAsync(
                userId,
                request.TargetCalendarId,
                allowExplicitDefaultCoachCalendar: request.GoalId.HasValue,
                cancellationToken: cancellationToken
            );

        var entity = new Habit { Id = Guid.NewGuid(), UserId = userId };
        ApplyRequest(entity, request, defaultStartDate: today);
        entity.TargetCalendarId = targetCalendarId;
        entity.TargetCalendarName = targetCalendarName;
        entity.SharingMode = request.SharingMode ?? HabitSharingMode.Independent;

        dbContext.Habits.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.HabitChanged,
            new { entity.Id },
            cancellationToken
        );

        return (await GetHabitByIdAsync(userId, entity.Id, today, cancellationToken))!;
    }

    public async Task<HabitDto?> UpdateHabitAsync(
        Guid userId,
        Guid habitId,
        UpsertHabitRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext
            .Habits.Include(h => h.Shares)
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var isOwner = entity.UserId == userId;
        var isCollaborator = entity.Shares.Any(s =>
            s.UserId == userId
            && s.Status == ShareStatus.Accepted
            && s.Role == ShareRole.Collaborator
        );
        if (!isOwner && !isCollaborator)
        {
            throw new ForbiddenException("You do not have permission to modify this habit.");
        }

        var previousTitle = entity.Title;
        var previousMinViableTitle = entity.MinimumViableTitle;
        var previousReminderMode = entity.CalendarReminderMode;
        var previousReminderMinutes = entity.CalendarReminderMinutes;
        var previousGoalId = entity.GoalId;
        var previousRoutineStackId = entity.RoutineStackId;
        var previousTargetCalendarId = entity.TargetCalendarId;
        var targetCalendarChanged = false;

        if (isOwner)
        {
            await ValidateUpsertAsync(userId, habitId, request, cancellationToken);
            var (resolvedCalId, resolvedCalName) =
                await calendarEventSyncer.ValidateAndResolveTargetCalendarAsync(
                    userId,
                    request.TargetCalendarId,
                    allowExplicitDefaultCoachCalendar: request.GoalId.HasValue,
                    cancellationToken: cancellationToken
                );
            ApplyRequest(entity, request, defaultStartDate: entity.StartDate);
            entity.TargetCalendarId = resolvedCalId;
            entity.TargetCalendarName = resolvedCalName;
            targetCalendarChanged = !string.Equals(
                previousTargetCalendarId,
                entity.TargetCalendarId,
                StringComparison.Ordinal
            );
            if (request.SharingMode.HasValue)
            {
                entity.SharingMode = request.SharingMode.Value;
            }
        }
        else
        {
            ValidateSharedFields(request);
            var collabShare = entity.Shares.First(s =>
                s.UserId == userId
                && s.Status == ShareStatus.Accepted
                && s.Role == ShareRole.Collaborator
            );
            var (resolvedCalId, resolvedCalName) =
                await calendarEventSyncer.ValidateAndResolveTargetCalendarAsync(
                    userId,
                    request.TargetCalendarId,
                    allowExplicitDefaultCoachCalendar: entity.GoalId.HasValue,
                    cancellationToken: cancellationToken
                );
            targetCalendarChanged = !string.Equals(
                collabShare.TargetCalendarId,
                resolvedCalId,
                StringComparison.Ordinal
            );
            ApplySharedFields(entity, request, defaultStartDate: entity.StartDate);
            collabShare.TargetCalendarId = resolvedCalId;
            collabShare.TargetCalendarName = resolvedCalName;
        }

        var routineChanged = isOwner && previousRoutineStackId != entity.RoutineStackId;
        var goalChanged = isOwner && previousGoalId != entity.GoalId;
        var reminderChanged =
            isOwner
            && (
                previousReminderMode != entity.CalendarReminderMode
                || previousReminderMinutes != entity.CalendarReminderMinutes
                || (entity.CalendarReminderMode is null && goalChanged)
            );

        var renamedBlocks = await PropagateHabitRenameToBlocksAsync(
            entity.UserId,
            entity,
            previousTitle,
            previousMinViableTitle,
            cancellationToken
        );

        var blocksToSync = new List<ScheduledBlock>(renamedBlocks);
        if (isOwner && (reminderChanged || routineChanged || goalChanged || targetCalendarChanged))
        {
            var routineIdsToSync = new HashSet<Guid>();
            if (entity.RoutineStackId.HasValue)
            {
                routineIdsToSync.Add(entity.RoutineStackId.Value);
            }
            if (routineChanged && previousRoutineStackId.HasValue)
            {
                routineIdsToSync.Add(previousRoutineStackId.Value);
            }

            var syncedReminderBlocks = await dbContext
                .ScheduledBlocks.Where(b =>
                    b.UserId == userId
                    && b.ExternalGoogleEventId != null
                    && b.ExternalGoogleEventId != ""
                    && b.Status != ScheduledBlockStatus.Completed
                    && b.Status != ScheduledBlockStatus.Skipped
                    && (
                        (
                            (reminderChanged || goalChanged || targetCalendarChanged)
                            && b.HabitId == entity.Id
                        )
                        || (
                            b.RoutineStackId != null
                            && routineIdsToSync.Contains(b.RoutineStackId.Value)
                        )
                    )
                )
                .ToListAsync(cancellationToken);

            var existingIds = blocksToSync.Select(b => b.Id).ToHashSet();
            foreach (var b in syncedReminderBlocks)
            {
                if (existingIds.Add(b.Id))
                {
                    blocksToSync.Add(b);
                }
            }
        }

        List<ScheduledBlock> collaboratorBlocksToSync = [];
        if (!isOwner && targetCalendarChanged)
        {
            collaboratorBlocksToSync = await dbContext
                .ScheduledBlocks.Where(b =>
                    b.UserId == userId
                    && b.HabitId == entity.Id
                    && b.ExternalGoogleEventId != null
                    && b.ExternalGoogleEventId != ""
                    && b.Status != ScheduledBlockStatus.Completed
                    && b.Status != ScheduledBlockStatus.Skipped
                )
                .ToListAsync(cancellationToken);
        }

        // Save first so BlockCalendarReminderLoader (AsNoTracking) observes the updated Habit settings.
        await dbContext.SaveChangesAsync(cancellationToken);

        if (isOwner && blocksToSync.Count > 0)
        {
            await calendarEventSyncer.SyncBlocksAsync(userId, blocksToSync, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        else if (!isOwner && collaboratorBlocksToSync.Count > 0)
        {
            await calendarEventSyncer.SyncBlocksAsync(
                userId,
                collaboratorBlocksToSync,
                cancellationToken
            );
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var recipients = GetHabitParticipantIds(entity);
        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.HabitChanged,
            new { entity.Id },
            cancellationToken
        );

        if (renamedBlocks.Count > 0 || reminderChanged || goalChanged || targetCalendarChanged)
        {
            await realtimeNotifier.NotifyUsersAsync(
                recipients,
                CoachRealtimeEvents.ScheduleUpdated,
                new
                {
                    Reason = targetCalendarChanged ? "HabitTargetCalendarUpdated"
                    : renamedBlocks.Count > 0 ? "HabitRenamed"
                    : "HabitReminderUpdated",
                    HabitId = entity.Id,
                },
                cancellationToken
            );
        }

        return await GetHabitByIdAsync(userId, entity.Id, null, cancellationToken);
    }

    private async Task<List<ScheduledBlock>> PropagateHabitRenameToBlocksAsync(
        Guid userId,
        Habit entity,
        string previousTitle,
        string? previousMinViableTitle,
        CancellationToken cancellationToken
    )
    {
        var titleChanged = !string.Equals(previousTitle, entity.Title, StringComparison.Ordinal);
        var minViableChanged = !string.Equals(
            previousMinViableTitle,
            entity.MinimumViableTitle,
            StringComparison.Ordinal
        );
        if (!titleChanged && !minViableChanged)
        {
            return [];
        }

        var activeBlocks = await dbContext
            .ScheduledBlocks.Where(b =>
                b.UserId == userId
                && b.HabitId == entity.Id
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToListAsync(cancellationToken);

        var expectedOldMinTitle = !string.IsNullOrWhiteSpace(previousMinViableTitle)
            ? previousMinViableTitle
            : $"{previousTitle} (Min Viable)";
        var newMinTitle = !string.IsNullOrWhiteSpace(entity.MinimumViableTitle)
            ? entity.MinimumViableTitle
            : $"{entity.Title} (Min Viable)";

        List<ScheduledBlock> renamed = [];
        foreach (var block in activeBlocks)
        {
            if (!block.IsMinimumViable)
            {
                if (
                    titleChanged
                    && string.Equals(block.Title, previousTitle, StringComparison.Ordinal)
                )
                {
                    block.Title = entity.Title;
                    renamed.Add(block);
                }
            }
            else if (string.Equals(block.Title, expectedOldMinTitle, StringComparison.Ordinal))
            {
                block.Title = newMinTitle;
                renamed.Add(block);
            }
        }

        return renamed;
    }

    public async Task<bool> DeleteHabitAsync(
        Guid userId,
        Guid habitId,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext
            .Habits.Include(h => h.Shares)
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to delete this habit.");
        }

        var recipients = GetHabitParticipantIds(entity);

        if (entity.Shares.Count > 0)
        {
            dbContext.HabitShares.RemoveRange(entity.Shares);
        }

        var stackedFollowers = await dbContext
            .Habits.Where(h => h.StackedAfterHabitId == habitId)
            .ToListAsync(cancellationToken);
        foreach (var follower in stackedFollowers)
        {
            follower.StackedAfterHabitId = null;
        }

        var passLinks = await dbContext
            .VacationPassHabits.Where(vh => vh.HabitId == habitId)
            .ToListAsync(cancellationToken);
        if (passLinks.Count > 0)
        {
            dbContext.VacationPassHabits.RemoveRange(passLinks);
        }

        var blocks = await dbContext
            .ScheduledBlocks.Where(b => b.HabitId == habitId)
            .ToListAsync(cancellationToken);
        foreach (var block in blocks)
        {
            block.HabitId = null;
        }

        dbContext.Habits.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.HabitChanged,
            new { Id = habitId },
            cancellationToken
        );

        return true;
    }

    public async Task<HabitLogDto> RecordLogAsync(
        Guid userId,
        Guid habitId,
        RecordHabitLogRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var habit =
            await dbContext
                .Habits.Include(h => h.User)
                .Include(h => h.Shares)
                .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        if (!CanCollaborateOnHabit(habit, userId))
        {
            throw new ForbiddenException("You do not have permission to log this habit.");
        }

        var effectiveLogUserId =
            habit.SharingMode == HabitSharingMode.SharedCompletion ? habit.UserId : userId;

        var mutationId = string.IsNullOrWhiteSpace(request.ClientMutationId)
            ? null
            : request.ClientMutationId.Trim();

        var localDate =
            request.LocalDate
            ?? await preferencesService.GetUserLocalDateAsync(
                userId,
                cancellationToken: cancellationToken
            );

        var stripeLock = GetLogStripeLock(habitId, effectiveLogUserId, localDate);
        await stripeLock.WaitAsync(cancellationToken);
        HabitLogDto dto;
        bool updatedScheduleBlocks;
        try
        {
            if (mutationId is not null)
            {
                var existingByMutation = await dbContext
                    .HabitLogs.AsNoTracking()
                    .Include(l => l.User)
                    .Include(l => l.LoggedByUser)
                    .FirstOrDefaultAsync(
                        l =>
                            l.ClientMutationId == mutationId
                            && (l.UserId == userId || l.LoggedByUserId == userId),
                        cancellationToken
                    );
                if (existingByMutation is not null)
                {
                    return CoachServiceHelpers.MapLogDto(existingByMutation);
                }
            }

            var log = await dbContext
                .HabitLogs.Include(l => l.User)
                .Include(l => l.LoggedByUser)
                .FirstOrDefaultAsync(
                    l =>
                        l.HabitId == habitId
                        && l.UserId == effectiveLogUserId
                        && l.LocalDate == localDate,
                    cancellationToken
                );

            var isNew = log is null;
            log ??= new HabitLog
            {
                Id = Guid.NewGuid(),
                UserId = effectiveLogUserId,
                HabitId = habitId,
                LocalDate = localDate,
            };

            decimal? nextValue = request.LoggedValue;
            if (request.IncrementBy.HasValue)
            {
                nextValue = Math.Max(0m, (log.LoggedValue ?? 0m) + request.IncrementBy.Value);
            }
            else if (!nextValue.HasValue && log.LoggedValue.HasValue && request.Status is null)
            {
                nextValue = log.LoggedValue;
            }

            var nextStatus = DetermineLogStatus(habit, request.Status, nextValue);
            log.Status = nextStatus;
            log.LoggedValue = nextValue;
            log.LoggedByUserId = userId;
            if (request.DurationSeconds.HasValue)
            {
                log.DurationSeconds = request.DurationSeconds.Value;
            }

            if (request.SlipReasonTags is not null)
            {
                log.SlipReasonTagsJson = CoachServiceHelpers.SerializeTags(request.SlipReasonTags);
            }
            else if (nextStatus is HabitLogStatus.Full or HabitLogStatus.MinimumViable)
            {
                log.SlipReasonTagsJson = null;
            }

            if (request.Note is not null)
            {
                log.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
            }

            log.CompletedAtUtc = nextStatus switch
            {
                HabitLogStatus.Full or HabitLogStatus.MinimumViable => DateTimeOffset.UtcNow,
                HabitLogStatus.InProgress => null,
                _ => log.CompletedAtUtc,
            };
            log.ClientMutationId = mutationId;

            if (isNew)
            {
                dbContext.HabitLogs.Add(log);
            }

            updatedScheduleBlocks = await SyncHabitLogToScheduledBlocksAsync(
                userId,
                habit,
                localDate,
                nextStatus,
                cancellationToken
            );

            await dbContext.SaveChangesAsync(cancellationToken);

            var actorUsername =
                habit.UserId == userId
                    ? habit.User.Username
                    : await dbContext
                        .Users.AsNoTracking()
                        .Where(u => u.Id == userId)
                        .Select(u => u.Username)
                        .FirstOrDefaultAsync(cancellationToken);

            dto = CoachServiceHelpers.MapLogDto(log) with
            {
                LoggedByUserId = userId,
                LoggedByUsername =
                    actorUsername ?? log.LoggedByUser?.Username ?? log.User?.Username,
            };
        }
        finally
        {
            stripeLock.Release();
        }

        var recipients = GetHabitParticipantIds(habit);
        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.HabitLogged,
            new
            {
                habitId,
                localDate,
                status = dto.Status,
                clientMutationId = dto.ClientMutationId,
            },
            cancellationToken
        );

        if (updatedScheduleBlocks)
        {
            await realtimeNotifier.NotifyUsersAsync(
                recipients,
                CoachRealtimeEvents.ScheduleUpdated,
                new
                {
                    Reason = "HabitLogged",
                    HabitId = habitId,
                    LocalDate = localDate,
                },
                cancellationToken
            );
        }

        return dto;
    }

    private async Task<bool> SyncHabitLogToScheduledBlocksAsync(
        Guid userId,
        Habit habit,
        DateOnly localDate,
        HabitLogStatus status,
        CancellationToken cancellationToken
    )
    {
        if (
            status
            is not (
                HabitLogStatus.Full
                or HabitLogStatus.MinimumViable
                or HabitLogStatus.PlannedSkip
            )
        )
        {
            return false;
        }

        var targetBlockStatus =
            status == HabitLogStatus.PlannedSkip
                ? ScheduledBlockStatus.Skipped
                : ScheduledBlockStatus.Completed;

        var isSharedCompletion = habit.SharingMode == HabitSharingMode.SharedCompletion;
        var participantIds = GetHabitParticipantIds(habit);

        var activeHabitBlocks = await dbContext
            .ScheduledBlocks.Where(b =>
                (isSharedCompletion ? participantIds.Contains(b.UserId) : b.UserId == userId)
                && b.HabitId == habit.Id
                && b.LocalDate == localDate
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToListAsync(cancellationToken);

        var changed = false;
        foreach (var block in activeHabitBlocks)
        {
            block.Status = targetBlockStatus;
            block.HasConflict = false;
            block.ConflictReason = null;
            changed = true;
        }

        if (
            status is HabitLogStatus.Full or HabitLogStatus.MinimumViable
            && habit.RoutineStackId.HasValue
            && habit.UserId == userId
        )
        {
            var stackMemberIds = await dbContext
                .Habits.AsNoTracking()
                .Where(h =>
                    h.UserId == userId
                    && h.RoutineStackId == habit.RoutineStackId.Value
                    && !h.IsArchived
                )
                .Select(h => h.Id)
                .ToListAsync(cancellationToken);

            if (stackMemberIds.Count > 0)
            {
                var completedMemberIds = await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        l.UserId == userId
                        && l.LocalDate == localDate
                        && stackMemberIds.Contains(l.HabitId)
                        && (
                            l.Status == HabitLogStatus.Full
                            || l.Status == HabitLogStatus.MinimumViable
                        )
                    )
                    .Select(l => l.HabitId)
                    .ToListAsync(cancellationToken);

                var completedSet = completedMemberIds.ToHashSet();
                completedSet.Add(habit.Id);

                if (stackMemberIds.All(completedSet.Contains))
                {
                    var activeRoutineBlocks = await dbContext
                        .ScheduledBlocks.Where(b =>
                            b.UserId == userId
                            && b.RoutineStackId == habit.RoutineStackId.Value
                            && b.LocalDate == localDate
                            && b.Status != ScheduledBlockStatus.Completed
                            && b.Status != ScheduledBlockStatus.Skipped
                        )
                        .ToListAsync(cancellationToken);

                    foreach (var routineBlock in activeRoutineBlocks)
                    {
                        routineBlock.Status = ScheduledBlockStatus.Completed;
                        routineBlock.HasConflict = false;
                        routineBlock.ConflictReason = null;
                        changed = true;
                    }
                }
            }
        }

        return changed;
    }

    public async Task<bool> DeleteLogAsync(
        Guid userId,
        Guid habitId,
        DateOnly localDate,
        CancellationToken cancellationToken = default
    )
    {
        var habit = await dbContext
            .Habits.AsNoTracking()
            .Include(h => h.Shares)
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);
        if (habit is null)
        {
            return false;
        }

        if (!CanCollaborateOnHabit(habit, userId))
        {
            throw new ForbiddenException("You do not have permission to modify this habit.");
        }

        var effectiveLogUserId =
            habit.SharingMode == HabitSharingMode.SharedCompletion ? habit.UserId : userId;

        var stripeLock = GetLogStripeLock(habitId, effectiveLogUserId, localDate);
        await stripeLock.WaitAsync(cancellationToken);
        try
        {
            var log = await dbContext.HabitLogs.FirstOrDefaultAsync(
                l =>
                    l.HabitId == habitId
                    && l.UserId == effectiveLogUserId
                    && l.LocalDate == localDate,
                cancellationToken
            );
            if (log is null)
            {
                return false;
            }

            dbContext.HabitLogs.Remove(log);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            stripeLock.Release();
        }

        await realtimeNotifier.NotifyUsersAsync(
            GetHabitParticipantIds(habit),
            CoachRealtimeEvents.HabitLogged,
            new { habitId, localDate },
            cancellationToken
        );

        return true;
    }

    public async Task<IReadOnlyList<HabitLogDto>> GetLogsAsync(
        Guid userId,
        Guid habitId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default
    )
    {
        var habit =
            await dbContext
                .Habits.AsNoTracking()
                .Include(h => h.Shares)
                .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        var accessRole = ResolveHabitAccessRole(habit, userId);
        if (accessRole is null)
        {
            throw new ForbiddenException("You do not have permission to view this habit's logs.");
        }

        var effectiveLogUserId =
            habit.SharingMode == HabitSharingMode.SharedCompletion
            || accessRole == ShareAccessRole.Viewer
                ? habit.UserId
                : userId;

        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Include(l => l.User)
            .Include(l => l.LoggedByUser)
            .Where(l =>
                l.HabitId == habitId
                && l.UserId == effectiveLogUserId
                && l.LocalDate >= fromDate
                && l.LocalDate <= toDate
            )
            .OrderByDescending(l => l.LocalDate)
            .ToListAsync(cancellationToken);

        return logs.Select(CoachServiceHelpers.MapLogDto).ToList();
    }

    public async Task<IReadOnlyList<VacationPassDto>> GetVacationPassesAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var passes = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(v => v.Habits)
            .Where(v => v.UserId == userId)
            .OrderByDescending(v => v.StartDate)
            .ToListAsync(cancellationToken);

        return passes.Select(MapVacationPassDto).ToList();
    }

    public async Task<VacationPassDto> CreateVacationPassAsync(
        Guid userId,
        UpsertVacationPassRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var title = request.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException(
                "Vacation pass title is required.",
                "Invalid vacation pass"
            );
        }

        if (request.EndDate < request.StartDate)
        {
            throw new DomainValidationException(
                "Vacation pass end date must be on or after start date.",
                "Invalid date range"
            );
        }

        var distinctHabitIds = (request.HabitIds ?? []).Distinct().ToList();
        if (!request.AppliesToAllHabits)
        {
            if (distinctHabitIds.Count == 0)
            {
                throw new DomainValidationException(
                    "Select at least one habit or choose 'All Habits'.",
                    "Missing habits"
                );
            }

            var habits = await dbContext
                .Habits.AsNoTracking()
                .Include(h => h.Shares)
                .Where(h => distinctHabitIds.Contains(h.Id))
                .ToListAsync(cancellationToken);

            if (habits.Count != distinctHabitIds.Count)
            {
                throw new DomainValidationException(
                    "One or more selected habits were not found.",
                    "Invalid habits"
                );
            }

            if (habits.Any(h => !CanCollaborateOnHabit(h, userId)))
            {
                throw new ForbiddenException(
                    "You do not have permission to attach another user's habit."
                );
            }
        }

        var pass = new VacationPass
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = title,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            AppliesToAllHabits = request.AppliesToAllHabits,
        };

        if (!request.AppliesToAllHabits)
        {
            foreach (var hid in distinctHabitIds)
            {
                pass.Habits.Add(new VacationPassHabit { VacationPassId = pass.Id, HabitId = hid });
            }
        }

        dbContext.VacationPasses.Add(pass);
        await dbContext.SaveChangesAsync(cancellationToken);

        var removedBlocksCount = await RemovePausedScheduledBlocksAsync(
            userId,
            pass,
            cancellationToken
        );

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.HabitChanged,
            new { pass.Id },
            cancellationToken
        );
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { VacationPassId = pass.Id, RemovedBlockCount = removedBlocksCount },
            cancellationToken
        );

        return MapVacationPassDto(pass, removedBlocksCount);
    }

    public async Task<bool> DeleteVacationPassAsync(
        Guid userId,
        Guid passId,
        CancellationToken cancellationToken = default
    )
    {
        var pass = await dbContext.VacationPasses.FirstOrDefaultAsync(
            v => v.Id == passId,
            cancellationToken
        );
        if (pass is null)
        {
            return false;
        }

        if (pass.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to delete this vacation pass."
            );
        }

        dbContext.VacationPasses.Remove(pass);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.HabitChanged,
            new { passId },
            cancellationToken
        );
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ScheduleUpdated,
            new { DeletedVacationPassId = passId },
            cancellationToken
        );

        return true;
    }

    private async Task<int> RemovePausedScheduledBlocksAsync(
        Guid userId,
        VacationPass pass,
        CancellationToken cancellationToken
    )
    {
        var candidateBlocks = await dbContext
            .ScheduledBlocks.Where(b =>
                b.UserId == userId
                && b.LocalDate >= pass.StartDate
                && b.LocalDate <= pass.EndDate
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToListAsync(cancellationToken);

        if (candidateBlocks.Count == 0)
        {
            return 0;
        }

        var routineIds = candidateBlocks
            .Where(b => b.RoutineStackId.HasValue)
            .Select(b => b.RoutineStackId!.Value)
            .Distinct()
            .ToList();

        Dictionary<Guid, List<Habit>> routineHabitsById =
            routineIds.Count == 0
                ? []
                : (
                    await dbContext
                        .Habits.AsNoTracking()
                        .Where(h =>
                            h.UserId == userId
                            && !h.IsArchived
                            && h.RoutineStackId != null
                            && routineIds.Contains(h.RoutineStackId.Value)
                        )
                        .ToListAsync(cancellationToken)
                )
                    .GroupBy(h => h.RoutineStackId!.Value)
                    .ToDictionary(g => g.Key, g => g.ToList());

        var overlappingPasses = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(v => v.Habits)
            .Where(v =>
                v.UserId == userId && v.EndDate >= pass.StartDate && v.StartDate <= pass.EndDate
            )
            .ToListAsync(cancellationToken);

        var affectedBlocks = candidateBlocks
            .Where(b =>
                CoachServiceHelpers.IsBlockPausedByVacation(
                    b.HabitId,
                    b.RoutineStackId,
                    b.LocalDate,
                    overlappingPasses,
                    routineHabitsById
                )
            )
            .ToList();

        if (affectedBlocks.Count == 0)
        {
            return 0;
        }

        await calendarEventSyncer.DeleteBlocksAsync(userId, affectedBlocks, cancellationToken);
        dbContext.ScheduledBlocks.RemoveRange(affectedBlocks);
        await dbContext.SaveChangesAsync(cancellationToken);
        return affectedBlocks.Count;
    }

    private async Task ValidateUpsertAsync(
        Guid userId,
        Guid? existingHabitId,
        UpsertHabitRequest request,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new DomainValidationException("Habit title is required.", "Invalid habit");
        }

        ValidateCadence(request);

        CoachServiceHelpers.NormalizePreferredWindows(
            request.PreferredWindows,
            request.PreferredWindowStartLocal,
            request.PreferredWindowEndLocal
        );

        CoachServiceHelpers.NormalizeCalendarReminderMinutes(
            request.CalendarReminderMode,
            request.CalendarReminderMinutes
        );

        if (request.GoalId.HasValue)
        {
            var goal =
                await dbContext
                    .Goals.AsNoTracking()
                    .Include(g => g.Shares)
                    .FirstOrDefaultAsync(g => g.Id == request.GoalId.Value, cancellationToken)
                ?? throw new DomainValidationException(
                    "Selected goal was not found.",
                    "Invalid goal"
                );
            var canLinkGoal =
                goal.UserId == userId
                || goal.Shares.Any(s =>
                    s.UserId == userId
                    && s.Status == ShareStatus.Accepted
                    && s.Role == ShareRole.Collaborator
                );
            if (!canLinkGoal)
            {
                throw new ForbiddenException("You do not have permission to link to this goal.");
            }
        }

        if (request.LifeAreaId.HasValue)
        {
            var area =
                await dbContext
                    .LifeAreas.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == request.LifeAreaId.Value, cancellationToken)
                ?? throw new DomainValidationException(
                    "Selected life area was not found.",
                    "Invalid life area"
                );
            if (area.UserId != userId)
            {
                throw new ForbiddenException("You do not have permission to use this life area.");
            }
        }

        if (request.RoutineStackId.HasValue)
        {
            var stack =
                await dbContext
                    .RoutineStacks.AsNoTracking()
                    .FirstOrDefaultAsync(
                        r => r.Id == request.RoutineStackId.Value,
                        cancellationToken
                    )
                ?? throw new DomainValidationException(
                    "Selected routine stack was not found.",
                    "Invalid routine stack"
                );
            if (stack.UserId != userId)
            {
                throw new ForbiddenException(
                    "You do not have permission to use this routine stack."
                );
            }
        }

        if (request.StackedAfterHabitId.HasValue)
        {
            if (existingHabitId.HasValue && request.StackedAfterHabitId.Value == existingHabitId)
            {
                throw new DomainValidationException(
                    "A habit cannot be stacked after itself.",
                    "Invalid habit stack"
                );
            }

            var anchor =
                await dbContext
                    .Habits.AsNoTracking()
                    .FirstOrDefaultAsync(
                        h => h.Id == request.StackedAfterHabitId.Value,
                        cancellationToken
                    )
                ?? throw new DomainValidationException(
                    "Selected anchor habit was not found.",
                    "Invalid habit stack"
                );
            if (anchor.UserId != userId)
            {
                throw new ForbiddenException(
                    "You do not have permission to stack after this habit."
                );
            }

            if (existingHabitId.HasValue)
            {
                await EnsureNoStackCycleAsync(
                    userId,
                    existingHabitId.Value,
                    request.StackedAfterHabitId.Value,
                    cancellationToken
                );
            }
        }
    }

    private async Task EnsureNoStackCycleAsync(
        Guid userId,
        Guid currentHabitId,
        Guid anchorHabitId,
        CancellationToken cancellationToken
    )
    {
        var map = await dbContext
            .Habits.AsNoTracking()
            .Where(h => h.UserId == userId && h.StackedAfterHabitId != null)
            .Select(h => new { h.Id, h.StackedAfterHabitId })
            .ToDictionaryAsync(x => x.Id, x => x.StackedAfterHabitId, cancellationToken);

        Guid? cursor = anchorHabitId;
        var visited = new HashSet<Guid> { currentHabitId };
        while (cursor.HasValue)
        {
            if (!visited.Add(cursor.Value))
            {
                throw new DomainValidationException(
                    "Habit stacking links cannot form a circular chain.",
                    "Circular habit stack"
                );
            }

            cursor = map.TryGetValue(cursor.Value, out var next) ? next : null;
        }
    }

    private static void ApplyRequest(
        Habit entity,
        UpsertHabitRequest request,
        DateOnly defaultStartDate
    )
    {
        entity.GoalId = request.GoalId;
        entity.LifeAreaId = request.LifeAreaId;
        entity.RoutineStackId = request.RoutineStackId;
        entity.RoutineOrder = request.RoutineStackId.HasValue ? request.RoutineOrder : null;
        entity.StackedAfterHabitId = request.StackedAfterHabitId;
        entity.Title = request.Title.Trim();
        entity.Description = TrimOrNull(request.Description);
        entity.Kind = request.Kind;
        entity.StartDate = request.StartDate ?? defaultStartDate;
        ApplyCadence(entity, request, entity.StartDate);
        entity.TargetValue = request.TargetValue;
        entity.TargetUnit = TrimOrNull(request.TargetUnit);
        entity.MinimumViableTitle = TrimOrNull(request.MinimumViableTitle);
        entity.MinimumViableTarget = request.MinimumViableTarget;
        entity.MaxAllowedValue =
            request.Kind == HabitKind.QuitAvoid ? request.MaxAllowedValue : null;
        entity.AutoCleanMode = request.Kind == HabitKind.QuitAvoid && request.AutoCleanMode;
        entity.CueText = TrimOrNull(request.CueText);
        entity.IfThenPlan = TrimOrNull(request.IfThenPlan);
        entity.WhyStatement = TrimOrNull(request.WhyStatement);
        var preferredWindows = CoachServiceHelpers.NormalizePreferredWindows(
            request.PreferredWindows,
            request.PreferredWindowStartLocal,
            request.PreferredWindowEndLocal
        );
        entity.PreferredWindowsJson = CoachServiceHelpers.SerializePreferredWindows(
            preferredWindows
        );
        entity.PreferredWindowStartLocal = preferredWindows.FirstOrDefault()?.StartLocal;
        entity.PreferredWindowEndLocal = preferredWindows.FirstOrDefault()?.EndLocal;
        entity.EstimatedMinutes = request.EstimatedMinutes ?? 20;
        entity.BufferMinutes = request.BufferMinutes ?? 0;
        entity.CalendarConflictMode = request.CalendarConflictMode;
        entity.ConflictCalendarIdsJson = CoachServiceHelpers.SerializeConflictCalendarIds(
            request.CalendarConflictMode,
            request.ConflictCalendarIds
        );
        entity.CalendarReminderMode = request.CalendarReminderMode;
        entity.CalendarReminderMinutes = CoachServiceHelpers.NormalizeCalendarReminderMinutes(
            request.CalendarReminderMode,
            request.CalendarReminderMinutes
        );
        entity.AutoScheduleEnabled =
            request.CadenceType != HabitCadenceType.Unscheduled && request.AutoScheduleEnabled;
        entity.RampEnabled =
            request.CadenceType != HabitCadenceType.Unscheduled && request.RampEnabled;
        entity.RampStepDelta = request.RampEnabled ? request.RampStepDelta : null;
        entity.RampIntervalWeeks = request.RampEnabled ? (request.RampIntervalWeeks ?? 2) : null;
        entity.RampMaxTarget = request.RampEnabled ? request.RampMaxTarget : null;
        entity.IsMutedForPush = request.IsMutedForPush;
        entity.IsArchived = request.IsArchived;
    }

    private static HabitLogStatus DetermineLogStatus(
        Habit habit,
        HabitLogStatus? explicitStatus,
        decimal? nextValue
    )
    {
        if (habit.Kind == HabitKind.QuitAvoid)
        {
            return AdherenceCalculator.EvaluateQuitAvoidStatus(
                nextValue,
                habit.MaxAllowedValue,
                explicitStatus
            );
        }

        if (explicitStatus.HasValue)
        {
            return explicitStatus.Value;
        }

        if (
            habit.Kind == HabitKind.Quantitative
            && habit.TargetValue.HasValue
            && nextValue.HasValue
        )
        {
            if (nextValue.Value >= habit.TargetValue.Value)
            {
                return HabitLogStatus.Full;
            }

            if (
                habit.MinimumViableTarget.HasValue
                && nextValue.Value >= habit.MinimumViableTarget.Value
            )
            {
                return HabitLogStatus.MinimumViable;
            }

            return HabitLogStatus.InProgress;
        }

        return HabitLogStatus.Full;
    }

    private static void ValidateSharedFields(UpsertHabitRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new DomainValidationException("Habit title is required.", "Invalid habit");
        }

        ValidateCadence(request);
    }

    private static void ValidateCadence(UpsertHabitRequest request)
    {
        switch (request.CadenceType)
        {
            case HabitCadenceType.Unscheduled:
            case HabitCadenceType.Daily:
                break;

            case HabitCadenceType.SpecificWeekdays:
                if ((request.WeekdaysMask ?? 0) <= 0)
                {
                    throw new DomainValidationException(
                        "Select at least one weekday for specific-weekday cadence.",
                        "Invalid cadence"
                    );
                }
                break;

            case HabitCadenceType.TimesPerWeek:
                if (request.TimesPerWeekTarget is null or < 1 or > 7)
                {
                    throw new DomainValidationException(
                        "Specify times per week (1–7).",
                        "Invalid cadence"
                    );
                }
                break;

            case HabitCadenceType.EveryNDays:
            {
                var interval = request.EveryNDaysInterval ?? request.RecurrenceInterval;
                if (interval is null or < 2 or > 365)
                {
                    throw new DomainValidationException(
                        "Specify the day interval (2–365).",
                        "Invalid cadence"
                    );
                }
                break;
            }

            case HabitCadenceType.EveryNWeeks:
                if (request.RecurrenceInterval is < 1 or > 52)
                {
                    throw new DomainValidationException(
                        "Specify the week interval (1–52).",
                        "Invalid cadence"
                    );
                }
                break;

            case HabitCadenceType.Monthly:
                if (request.RecurrenceInterval is < 1 or > 24)
                {
                    throw new DomainValidationException(
                        "Specify the month interval (1–24).",
                        "Invalid cadence"
                    );
                }
                ValidateMonthlyPatternFields(request);
                break;

            case HabitCadenceType.Yearly:
                if (request.RecurrenceInterval is < 1 or > 10)
                {
                    throw new DomainValidationException(
                        "Specify the year interval (1–10).",
                        "Invalid cadence"
                    );
                }
                if (request.RecurrenceMonthOfYear is < 1 or > 12)
                {
                    throw new DomainValidationException(
                        "Specify a valid month of year (1–12).",
                        "Invalid cadence"
                    );
                }
                ValidateMonthlyPatternFields(request);
                break;
        }
    }

    private static void ValidateMonthlyPatternFields(UpsertHabitRequest request)
    {
        var pattern = request.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth;
        if (!Enum.IsDefined(pattern))
        {
            throw new DomainValidationException(
                "Invalid monthly recurrence pattern.",
                "Invalid cadence"
            );
        }

        if (pattern == RecurrenceMonthlyPattern.DayOfMonth)
        {
            if (request.RecurrenceDayOfMonth is < 1 or > 31)
            {
                throw new DomainValidationException(
                    "Specify a valid day of month (1–31).",
                    "Invalid cadence"
                );
            }
        }
        else if (pattern == RecurrenceMonthlyPattern.OrdinalWeekday)
        {
            if (
                request.RecurrenceMonthlyOrdinal.HasValue
                && !Enum.IsDefined(request.RecurrenceMonthlyOrdinal.Value)
            )
            {
                throw new DomainValidationException("Invalid monthly ordinal.", "Invalid cadence");
            }

            if (
                request.RecurrenceMonthlyDayType.HasValue
                && !Enum.IsDefined(request.RecurrenceMonthlyDayType.Value)
            )
            {
                throw new DomainValidationException("Invalid monthly day type.", "Invalid cadence");
            }
        }
    }

    private static void ApplyCadence(
        Habit entity,
        UpsertHabitRequest request,
        DateOnly effectiveStartDate
    )
    {
        entity.CadenceType = request.CadenceType;
        entity.WeekdaysMask = null;
        entity.TimesPerWeekTarget = null;
        entity.EveryNDaysInterval = null;
        entity.RecurrenceInterval = null;
        entity.RecurrenceDayOfMonth = null;
        entity.RecurrenceMonthOfYear = null;
        entity.RecurrenceMonthlyPattern = null;
        entity.RecurrenceMonthlyOrdinal = null;
        entity.RecurrenceMonthlyDayType = null;

        switch (request.CadenceType)
        {
            case HabitCadenceType.Unscheduled:
                break;

            case HabitCadenceType.Daily:
                entity.WeekdaysMask = CoachWeekdayMask.AllDays;
                break;

            case HabitCadenceType.SpecificWeekdays:
                entity.WeekdaysMask =
                    (request.WeekdaysMask ?? CoachWeekdayMask.Weekdays) & CoachWeekdayMask.AllDays;
                break;

            case HabitCadenceType.TimesPerWeek:
                entity.WeekdaysMask = CoachWeekdayMask.AllDays;
                entity.TimesPerWeekTarget = Math.Clamp(request.TimesPerWeekTarget ?? 3, 1, 7);
                break;

            case HabitCadenceType.EveryNDays:
                entity.WeekdaysMask = CoachWeekdayMask.AllDays;
                entity.EveryNDaysInterval = Math.Clamp(
                    request.EveryNDaysInterval ?? request.RecurrenceInterval ?? 2,
                    2,
                    365
                );
                break;

            case HabitCadenceType.EveryNWeeks:
                entity.RecurrenceInterval = Math.Clamp(request.RecurrenceInterval ?? 2, 1, 52);
                entity.WeekdaysMask = request.WeekdaysMask is > 0
                    ? request.WeekdaysMask.Value & CoachWeekdayMask.AllDays
                    : null;
                break;

            case HabitCadenceType.Monthly:
                entity.RecurrenceInterval = Math.Clamp(request.RecurrenceInterval ?? 1, 1, 24);
                ApplyMonthlyPattern(entity, request, effectiveStartDate.Day);
                break;

            case HabitCadenceType.Yearly:
                entity.RecurrenceInterval = Math.Clamp(request.RecurrenceInterval ?? 1, 1, 10);
                entity.RecurrenceMonthOfYear = Math.Clamp(
                    request.RecurrenceMonthOfYear ?? effectiveStartDate.Month,
                    1,
                    12
                );
                ApplyMonthlyPattern(entity, request, effectiveStartDate.Day);
                break;
        }
    }

    private static void ApplyMonthlyPattern(
        Habit entity,
        UpsertHabitRequest request,
        int fallbackDay
    )
    {
        var pattern = request.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth;
        entity.RecurrenceMonthlyPattern = pattern;

        switch (pattern)
        {
            case RecurrenceMonthlyPattern.LastDayOfMonth:
                entity.RecurrenceDayOfMonth = null;
                entity.RecurrenceMonthlyOrdinal = null;
                entity.RecurrenceMonthlyDayType = null;
                break;

            case RecurrenceMonthlyPattern.OrdinalWeekday:
                entity.RecurrenceDayOfMonth = null;
                entity.RecurrenceMonthlyOrdinal =
                    request.RecurrenceMonthlyOrdinal ?? RecurrenceMonthlyOrdinal.First;
                entity.RecurrenceMonthlyDayType =
                    request.RecurrenceMonthlyDayType ?? RecurrenceMonthlyDayType.Monday;
                break;

            default:
                entity.RecurrenceDayOfMonth = Math.Clamp(
                    request.RecurrenceDayOfMonth ?? fallbackDay,
                    1,
                    31
                );
                entity.RecurrenceMonthlyOrdinal = null;
                entity.RecurrenceMonthlyDayType = null;
                break;
        }
    }

    private static void ApplySharedFields(
        Habit entity,
        UpsertHabitRequest request,
        DateOnly defaultStartDate
    )
    {
        entity.Title = request.Title.Trim();
        entity.Description = TrimOrNull(request.Description);
        entity.Kind = request.Kind;
        entity.StartDate = request.StartDate ?? defaultStartDate;
        ApplyCadence(entity, request, entity.StartDate);
        entity.TargetValue = request.TargetValue;
        entity.TargetUnit = TrimOrNull(request.TargetUnit);
        entity.MinimumViableTitle = TrimOrNull(request.MinimumViableTitle);
        entity.MinimumViableTarget = request.MinimumViableTarget;
        entity.MaxAllowedValue =
            request.Kind == HabitKind.QuitAvoid ? request.MaxAllowedValue : null;
        entity.AutoCleanMode = request.Kind == HabitKind.QuitAvoid && request.AutoCleanMode;
        entity.CueText = TrimOrNull(request.CueText);
        entity.IfThenPlan = TrimOrNull(request.IfThenPlan);
        entity.WhyStatement = TrimOrNull(request.WhyStatement);
        entity.EstimatedMinutes = request.EstimatedMinutes ?? 20;
        entity.BufferMinutes = request.BufferMinutes ?? 0;
    }

    private static ShareAccessRole? ResolveHabitAccessRole(Habit habit, Guid userId)
    {
        if (habit.UserId == userId)
        {
            return ShareAccessRole.Owner;
        }

        var share = habit.Shares.FirstOrDefault(s =>
            s.UserId == userId && s.Status == ShareStatus.Accepted
        );
        if (share is null)
        {
            return null;
        }

        return share.Role == ShareRole.Collaborator
            ? ShareAccessRole.Collaborator
            : ShareAccessRole.Viewer;
    }

    private static bool CanCollaborateOnHabit(Habit habit, Guid userId) =>
        ResolveHabitAccessRole(habit, userId)
            is ShareAccessRole.Owner
                or ShareAccessRole.Collaborator;

    private static List<Guid> GetHabitParticipantIds(Habit habit) =>
        habit
            .Shares.Where(s => s.Status == ShareStatus.Accepted)
            .Select(s => s.UserId)
            .Append(habit.UserId)
            .Distinct()
            .ToList();

    private async Task<IReadOnlyList<HabitDto>> MapHabitsAsync(
        Guid userId,
        IReadOnlyList<Habit> habits,
        DateOnly today,
        CancellationToken cancellationToken
    )
    {
        if (habits.Count == 0)
        {
            return [];
        }

        var habitIds = habits.Select(h => h.Id).ToList();
        var minDate = today.AddDays(-365);

        var participantUserIds = habits
            .SelectMany(h =>
                h.Shares.Where(s => s.Status == ShareStatus.Accepted)
                    .Select(s => s.UserId)
                    .Append(h.UserId)
            )
            .Append(userId)
            .Distinct()
            .ToList();

        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Include(l => l.User)
            .Include(l => l.LoggedByUser)
            .Where(l =>
                habitIds.Contains(l.HabitId)
                && l.LocalDate >= minDate
                && participantUserIds.Contains(l.UserId)
            )
            .ToListAsync(cancellationToken);

        var passes = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(v => v.Habits)
            .Where(v => participantUserIds.Contains(v.UserId))
            .ToListAsync(cancellationToken);

        var logsByHabit = logs.GroupBy(l => l.HabitId).ToDictionary(g => g.Key, g => g.ToList());
        var passesByUser = passes.GroupBy(p => p.UserId).ToDictionary(g => g.Key, g => g.ToList());

        return habits
            .Select(h =>
            {
                var isOwner = h.UserId == userId;
                var accessRole = ResolveHabitAccessRole(h, userId) ?? ShareAccessRole.Viewer;
                var allHabitLogs = logsByHabit.GetValueOrDefault(h.Id) ?? [];
                var selectedLogs = CoachServiceHelpers.SelectLogsForHabit(
                    h,
                    userId,
                    accessRole,
                    allHabitLogs
                );
                var userPasses = passesByUser.GetValueOrDefault(userId) ?? [];

                var visibleMembers = (
                    isOwner ? h.Shares : h.Shares.Where(s => s.Status == ShareStatus.Accepted)
                )
                    .OrderBy(s => s.Status)
                    .ThenBy(s => s.User.Username)
                    .Select(s => new SharedMemberDto(
                        s.Id,
                        s.UserId,
                        s.User.Username,
                        s.User.Email,
                        s.Role,
                        s.Status,
                        s.CreatedAt,
                        s.RespondedAtUtc
                    ))
                    .ToList();

                var hideGoalLink =
                    h.GoalId.HasValue
                    && !isOwner
                    && h.Goal is not null
                    && h.Goal.UserId != userId
                    && !h.Goal.Shares.Any(s =>
                        s.UserId == userId && s.Status == ShareStatus.Accepted
                    );

                IReadOnlyList<HabitParticipantStatusDto>? participantStatuses = null;
                var acceptedShares = h.Shares.Where(s => s.Status == ShareStatus.Accepted).ToList();
                if (acceptedShares.Count > 0)
                {
                    var participants = new List<(
                        Guid UserId,
                        string Username,
                        ShareAccessRole Role
                    )>
                    {
                        (h.UserId, h.User?.Username ?? "Owner", ShareAccessRole.Owner),
                    };
                    foreach (var s in acceptedShares.Where(s => s.Role == ShareRole.Collaborator))
                    {
                        participants.Add((s.UserId, s.User.Username, ShareAccessRole.Collaborator));
                    }

                    participantStatuses = participants
                        .Select(p =>
                        {
                            var pLogs =
                                h.SharingMode == HabitSharingMode.SharedCompletion
                                    ? CoachServiceHelpers.SelectLogsForHabit(
                                        h,
                                        p.UserId,
                                        p.Role,
                                        allHabitLogs
                                    )
                                    : allHabitLogs.Where(l => l.UserId == p.UserId).ToList();
                            var pPasses = passesByUser.GetValueOrDefault(p.UserId) ?? [];
                            var pSnap = CoachServiceHelpers.EvaluateHabitSnapshot(
                                h,
                                pLogs,
                                pPasses,
                                today
                            );
                            return new HabitParticipantStatusDto(
                                p.UserId,
                                p.Username,
                                p.Role,
                                pSnap.TodayLog?.Status,
                                pSnap.TodayLog?.LoggedValue,
                                pSnap.CurrentStreak,
                                pSnap.Rolling30DayConsistency,
                                pSnap.IsOnVacationToday
                            );
                        })
                        .ToList();
                }

                var userShare = h.Shares.FirstOrDefault(s =>
                    s.UserId == userId && s.Status == ShareStatus.Accepted
                );
                var targetCalendarId =
                    isOwner ? h.TargetCalendarId
                    : accessRole == ShareAccessRole.Collaborator ? userShare?.TargetCalendarId
                    : null;
                var targetCalendarName =
                    isOwner ? h.TargetCalendarName
                    : accessRole == ShareAccessRole.Collaborator ? userShare?.TargetCalendarName
                    : null;

                return CoachServiceHelpers.MapHabitDto(
                    h,
                    selectedLogs,
                    userPasses,
                    today,
                    accessRole,
                    h.User?.Username,
                    visibleMembers,
                    participantStatuses,
                    hideGoalLink,
                    targetCalendarId,
                    targetCalendarName
                );
            })
            .ToList();
    }

    private static VacationPassDto MapVacationPassDto(
        VacationPass v,
        int removedScheduledBlocksCount = 0
    ) =>
        new(
            v.Id,
            v.Title,
            v.StartDate,
            v.EndDate,
            v.AppliesToAllHabits,
            v.Habits.Select(h => h.HabitId).ToList(),
            v.CreatedAt,
            v.ModifiedAt,
            removedScheduledBlocksCount
        );

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
