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
            .Include(h => h.Goal)
            .Include(h => h.LifeArea)
            .Include(h => h.RoutineStack)
            .Include(h => h.StackedAfterHabit)
            .Where(h => h.UserId == userId);

        if (!includeArchived)
        {
            query = query.Where(h => !h.IsArchived);
        }

        if (lifeAreaId.HasValue)
        {
            query = query.Where(h => h.LifeAreaId == lifeAreaId.Value);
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
            .Include(h => h.Goal)
            .Include(h => h.LifeArea)
            .Include(h => h.RoutineStack)
            .Include(h => h.StackedAfterHabit)
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);

        if (habit is null)
        {
            return null;
        }

        if (habit.UserId != userId)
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

        var entity = new Habit { Id = Guid.NewGuid(), UserId = userId };
        ApplyRequest(entity, request, defaultStartDate: today);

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

        var entity = await dbContext.Habits.FirstOrDefaultAsync(
            h => h.Id == habitId,
            cancellationToken
        );
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to modify this habit.");
        }

        var previousTitle = entity.Title;
        var previousMinViableTitle = entity.MinimumViableTitle;
        var previousReminderMode = entity.CalendarReminderMode;
        var previousReminderMinutes = entity.CalendarReminderMinutes;
        var previousGoalId = entity.GoalId;
        var previousRoutineStackId = entity.RoutineStackId;

        await ValidateUpsertAsync(userId, habitId, request, cancellationToken);
        ApplyRequest(entity, request, defaultStartDate: entity.StartDate);

        var routineChanged = previousRoutineStackId != entity.RoutineStackId;
        var reminderChanged =
            previousReminderMode != entity.CalendarReminderMode
            || previousReminderMinutes != entity.CalendarReminderMinutes
            || (entity.CalendarReminderMode is null && previousGoalId != entity.GoalId);

        var renamedBlocks = await PropagateHabitRenameToBlocksAsync(
            userId,
            entity,
            previousTitle,
            previousMinViableTitle,
            cancellationToken
        );

        var blocksToSync = new List<ScheduledBlock>(renamedBlocks);
        if (reminderChanged || routineChanged)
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
                        (reminderChanged && b.HabitId == entity.Id)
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

        // Save first so BlockCalendarReminderLoader (AsNoTracking) observes the updated Habit settings.
        await dbContext.SaveChangesAsync(cancellationToken);

        if (blocksToSync.Count > 0)
        {
            await calendarEventSyncer.SyncBlocksAsync(userId, blocksToSync, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.HabitChanged,
            new { entity.Id },
            cancellationToken
        );

        if (renamedBlocks.Count > 0 || reminderChanged)
        {
            await realtimeNotifier.NotifyUserAsync(
                userId,
                CoachRealtimeEvents.ScheduleUpdated,
                new
                {
                    Reason = renamedBlocks.Count > 0 ? "HabitRenamed" : "HabitReminderUpdated",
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
        var entity = await dbContext.Habits.FirstOrDefaultAsync(
            h => h.Id == habitId,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to delete this habit.");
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

        await realtimeNotifier.NotifyUserAsync(
            userId,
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
            await dbContext.Habits.FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        if (habit.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to log this habit.");
        }

        var mutationId = string.IsNullOrWhiteSpace(request.ClientMutationId)
            ? null
            : request.ClientMutationId.Trim();

        if (mutationId is not null)
        {
            var existingByMutation = await dbContext
                .HabitLogs.AsNoTracking()
                .FirstOrDefaultAsync(
                    l => l.UserId == userId && l.ClientMutationId == mutationId,
                    cancellationToken
                );
            if (existingByMutation is not null)
            {
                return CoachServiceHelpers.MapLogDto(existingByMutation);
            }
        }

        var localDate =
            request.LocalDate
            ?? await preferencesService.GetUserLocalDateAsync(
                userId,
                cancellationToken: cancellationToken
            );

        var log = await dbContext.HabitLogs.FirstOrDefaultAsync(
            l => l.HabitId == habitId && l.LocalDate == localDate,
            cancellationToken
        );

        var isNew = log is null;
        log ??= new HabitLog
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            HabitId = habitId,
            LocalDate = localDate,
        };

        decimal? nextValue = request.LoggedValue;
        if (request.IncrementBy.HasValue)
        {
            nextValue = (log.LoggedValue ?? 0m) + request.IncrementBy.Value;
        }
        else if (!nextValue.HasValue && log.LoggedValue.HasValue && request.Status is null)
        {
            nextValue = log.LoggedValue;
        }

        var nextStatus = DetermineLogStatus(habit, request.Status, nextValue);
        log.Status = nextStatus;
        log.LoggedValue = nextValue;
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

        log.CompletedAtUtc = nextStatus is HabitLogStatus.Full or HabitLogStatus.MinimumViable
            ? DateTimeOffset.UtcNow
            : log.CompletedAtUtc;
        log.ClientMutationId = mutationId;

        if (isNew)
        {
            dbContext.HabitLogs.Add(log);
        }

        var updatedScheduleBlocks = await SyncHabitLogToScheduledBlocksAsync(
            userId,
            habit,
            localDate,
            nextStatus,
            cancellationToken
        );

        await dbContext.SaveChangesAsync(cancellationToken);

        var dto = CoachServiceHelpers.MapLogDto(log);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.HabitLogged,
            new
            {
                habitId,
                localDate,
                status = dto.Status,
            },
            cancellationToken
        );

        if (updatedScheduleBlocks)
        {
            await realtimeNotifier.NotifyUserAsync(
                userId,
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

        var activeHabitBlocks = await dbContext
            .ScheduledBlocks.Where(b =>
                b.UserId == userId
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
            .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken);
        if (habit is null)
        {
            return false;
        }

        if (habit.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to modify this habit.");
        }

        var log = await dbContext.HabitLogs.FirstOrDefaultAsync(
            l => l.HabitId == habitId && l.LocalDate == localDate,
            cancellationToken
        );
        if (log is null)
        {
            return false;
        }

        dbContext.HabitLogs.Remove(log);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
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
                .FirstOrDefaultAsync(h => h.Id == habitId, cancellationToken)
            ?? throw new NotFoundException($"Habit '{habitId}' was not found.");

        if (habit.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to view this habit's logs.");
        }

        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Where(l => l.HabitId == habitId && l.LocalDate >= fromDate && l.LocalDate <= toDate)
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
                .Where(h => distinctHabitIds.Contains(h.Id))
                .ToListAsync(cancellationToken);

            if (habits.Count != distinctHabitIds.Count)
            {
                throw new DomainValidationException(
                    "One or more selected habits were not found.",
                    "Invalid habits"
                );
            }

            if (habits.Any(h => h.UserId != userId))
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

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.HabitChanged,
            new { pass.Id },
            cancellationToken
        );

        return MapVacationPassDto(pass);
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

        return true;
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

        if (
            request.CadenceType == HabitCadenceType.SpecificWeekdays
            && (request.WeekdaysMask ?? 0) <= 0
        )
        {
            throw new DomainValidationException(
                "Select at least one weekday for specific-weekday cadence.",
                "Invalid cadence"
            );
        }

        if (
            request.CadenceType == HabitCadenceType.TimesPerWeek
            && request.TimesPerWeekTarget is null
        )
        {
            throw new DomainValidationException("Specify times per week (1–7).", "Invalid cadence");
        }

        if (
            request.CadenceType == HabitCadenceType.EveryNDays
            && request.EveryNDaysInterval is null
        )
        {
            throw new DomainValidationException(
                "Specify the day interval (>= 2).",
                "Invalid cadence"
            );
        }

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
                    .FirstOrDefaultAsync(g => g.Id == request.GoalId.Value, cancellationToken)
                ?? throw new DomainValidationException(
                    "Selected goal was not found.",
                    "Invalid goal"
                );
            if (goal.UserId != userId)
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
        entity.CadenceType = request.CadenceType;
        entity.WeekdaysMask =
            request.CadenceType == HabitCadenceType.SpecificWeekdays
                ? (request.WeekdaysMask ?? CoachWeekdayMask.Weekdays)
                : CoachWeekdayMask.AllDays;
        entity.TimesPerWeekTarget =
            request.CadenceType == HabitCadenceType.TimesPerWeek
                ? (request.TimesPerWeekTarget ?? 3)
                : null;
        entity.EveryNDaysInterval =
            request.CadenceType == HabitCadenceType.EveryNDays
                ? (request.EveryNDaysInterval ?? 2)
                : null;
        entity.StartDate = request.StartDate ?? defaultStartDate;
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
        entity.AutoScheduleEnabled = request.AutoScheduleEnabled;
        entity.RampEnabled = request.RampEnabled;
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
        }

        return HabitLogStatus.Full;
    }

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

        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Where(l => habitIds.Contains(l.HabitId) && l.LocalDate >= minDate)
            .ToListAsync(cancellationToken);

        var passes = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(v => v.Habits)
            .Where(v => v.UserId == userId)
            .ToListAsync(cancellationToken);

        var logsByHabit = logs.GroupBy(l => l.HabitId).ToDictionary(g => g.Key, g => g.ToList());

        return habits
            .Select(h =>
                CoachServiceHelpers.MapHabitDto(
                    h,
                    logsByHabit.GetValueOrDefault(h.Id) ?? [],
                    passes,
                    today
                )
            )
            .ToList();
    }

    private static VacationPassDto MapVacationPassDto(VacationPass v) =>
        new(
            v.Id,
            v.Title,
            v.StartDate,
            v.EndDate,
            v.AppliesToAllHabits,
            v.Habits.Select(h => h.HabitId).ToList(),
            v.CreatedAt,
            v.ModifiedAt
        );

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
