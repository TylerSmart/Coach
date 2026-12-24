using System.Text.Json;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class GoalService(
    AppDbContext dbContext,
    ICoachPreferencesService preferencesService,
    ICoachRealtimeNotifier realtimeNotifier,
    ICoachCalendarEventSyncer calendarEventSyncer
) : IGoalService
{
    public async Task<IReadOnlyList<GoalDto>> GetGoalsAsync(
        Guid userId,
        GoalStatus? status = null,
        Guid? lifeAreaId = null,
        bool includeArchived = false,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext
            .Goals.AsNoTracking()
            .Include(g => g.LifeArea)
            .Include(g => g.Milestones.OrderBy(m => m.SortOrder).ThenBy(m => m.DueDate))
            .Where(g => g.UserId == userId);

        if (status.HasValue)
        {
            query = query.Where(g => g.Status == status.Value);
        }
        else if (!includeArchived)
        {
            query = query.Where(g => g.Status != GoalStatus.Archived);
        }

        if (lifeAreaId.HasValue)
        {
            query = query.Where(g => g.LifeAreaId == lifeAreaId.Value);
        }

        var goals = await query
            .OrderBy(g => g.Status)
            .ThenBy(g => g.SortOrder)
            .ThenByDescending(g => g.ModifiedAt)
            .ToListAsync(cancellationToken);

        return await MapGoalsAsync(userId, goals, cancellationToken);
    }

    public async Task<GoalDto?> GetGoalByIdAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    )
    {
        var goal = await dbContext
            .Goals.AsNoTracking()
            .Include(g => g.LifeArea)
            .Include(g => g.Milestones.OrderBy(m => m.SortOrder).ThenBy(m => m.DueDate))
            .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken);

        if (goal is null)
        {
            return null;
        }

        if (goal.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to access this goal.");
        }

        var mapped = await MapGoalsAsync(userId, [goal], cancellationToken);
        return mapped[0];
    }

    public async Task<GoalDto> CreateGoalAsync(
        Guid userId,
        UpsertGoalRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var title = request.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException("Goal title is required.", "Invalid goal");
        }

        await ValidateLifeAreaOwnershipAsync(userId, request.LifeAreaId, cancellationToken);

        var reminderMinutes = CoachServiceHelpers.NormalizeCalendarReminderMinutes(
            request.CalendarReminderMode,
            request.CalendarReminderMinutes
        );

        var entity = new Goal
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            LifeAreaId = request.LifeAreaId,
            Title = title,
            Description = TrimOrNull(request.Description),
            WhyStatement = TrimOrNull(request.WhyStatement),
            Status = request.Status,
            TargetDate = request.TargetDate,
            TargetValue = request.TargetValue,
            TargetUnit = TrimOrNull(request.TargetUnit),
            CurrentValue = request.CurrentValue ?? (request.TargetValue.HasValue ? 0m : null),
            SortOrder = request.SortOrder,
            CalendarConflictMode = request.CalendarConflictMode,
            ConflictCalendarIdsJson = SerializeConflictCalendarIds(
                request.CalendarConflictMode,
                request.ConflictCalendarIds
            ),
            CalendarReminderMode = request.CalendarReminderMode,
            CalendarReminderMinutes = reminderMinutes,
        };

        dbContext.Goals.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.GoalChanged,
            new { entity.Id },
            cancellationToken
        );

        return (await GetGoalByIdAsync(userId, entity.Id, cancellationToken))!;
    }

    public async Task<GoalDto?> UpdateGoalAsync(
        Guid userId,
        Guid goalId,
        UpsertGoalRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext.Goals.FirstOrDefaultAsync(
            g => g.Id == goalId,
            cancellationToken
        );
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to update this goal.");
        }

        var title = request.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException("Goal title is required.", "Invalid goal");
        }

        await ValidateLifeAreaOwnershipAsync(userId, request.LifeAreaId, cancellationToken);

        var previousTitle = entity.Title;
        var previousReminderMode = entity.CalendarReminderMode;
        var previousReminderMinutes = entity.CalendarReminderMinutes;
        var reminderMinutes = CoachServiceHelpers.NormalizeCalendarReminderMinutes(
            request.CalendarReminderMode,
            request.CalendarReminderMinutes
        );

        entity.LifeAreaId = request.LifeAreaId;
        entity.Title = title;
        entity.Description = TrimOrNull(request.Description);
        entity.WhyStatement = TrimOrNull(request.WhyStatement);
        entity.Status = request.Status;
        entity.TargetDate = request.TargetDate;
        entity.TargetValue = request.TargetValue;
        entity.TargetUnit = TrimOrNull(request.TargetUnit);
        entity.CurrentValue = request.CurrentValue;
        entity.SortOrder = request.SortOrder;
        entity.CalendarConflictMode = request.CalendarConflictMode;
        entity.ConflictCalendarIdsJson = SerializeConflictCalendarIds(
            request.CalendarConflictMode,
            request.ConflictCalendarIds
        );
        entity.CalendarReminderMode = request.CalendarReminderMode;
        entity.CalendarReminderMinutes = reminderMinutes;

        var reminderChanged =
            previousReminderMode != entity.CalendarReminderMode
            || previousReminderMinutes != entity.CalendarReminderMinutes;

        var renamedBlocks = await PropagateGoalRenameToBlocksAsync(
            userId,
            entity.Id,
            previousTitle,
            title,
            cancellationToken
        );

        var blocksToSync = new List<ScheduledBlock>(renamedBlocks);
        if (reminderChanged)
        {
            var reminderBlocks = await GetActiveSyncedBlocksForGoalReminderAsync(
                userId,
                entity.Id,
                cancellationToken
            );
            var existingIds = blocksToSync.Select(b => b.Id).ToHashSet();
            foreach (var b in reminderBlocks)
            {
                if (existingIds.Add(b.Id))
                {
                    blocksToSync.Add(b);
                }
            }
        }

        // Save first so BlockCalendarReminderLoader (AsNoTracking) observes the updated Goal reminder settings.
        await dbContext.SaveChangesAsync(cancellationToken);

        if (blocksToSync.Count > 0)
        {
            await calendarEventSyncer.SyncBlocksAsync(userId, blocksToSync, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.GoalChanged,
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
                    Reason = renamedBlocks.Count > 0 ? "GoalRenamed" : "GoalReminderUpdated",
                    GoalId = entity.Id,
                },
                cancellationToken
            );
        }

        return await GetGoalByIdAsync(userId, entity.Id, cancellationToken);
    }

    public async Task<bool> DeleteGoalAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.Goals.FirstOrDefaultAsync(
            g => g.Id == goalId,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to delete this goal.");
        }

        var linkedHabits = await dbContext
            .Habits.Where(h => h.GoalId == goalId)
            .ToListAsync(cancellationToken);
        foreach (var habit in linkedHabits)
        {
            habit.GoalId = null;
        }

        var milestoneIds = await dbContext
            .GoalMilestones.Where(m => m.GoalId == goalId)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
        if (milestoneIds.Count > 0)
        {
            var msBlocks = await dbContext
                .ScheduledBlocks.Where(b =>
                    b.GoalMilestoneId != null && milestoneIds.Contains(b.GoalMilestoneId.Value)
                )
                .ToListAsync(cancellationToken);
            foreach (var b in msBlocks)
            {
                b.GoalMilestoneId = null;
            }
        }

        dbContext.Goals.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        return true;
    }

    public async Task<GoalMilestoneDto> CreateMilestoneAsync(
        Guid userId,
        Guid goalId,
        UpsertGoalMilestoneRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var goal =
            await dbContext.Goals.FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken)
            ?? throw new NotFoundException($"Goal '{goalId}' was not found.");

        if (goal.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to add milestones to this goal."
            );
        }

        var title = request.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException(
                "Milestone title is required.",
                "Invalid milestone"
            );
        }

        var milestone = new GoalMilestone
        {
            Id = Guid.NewGuid(),
            GoalId = goalId,
            Title = title,
            Notes = TrimOrNull(request.Notes),
            DueDate = request.DueDate,
            EstimatedMinutes = request.EstimatedMinutes,
            SortOrder = request.SortOrder,
            IsCompleted = request.IsCompleted,
            CompletedAtUtc = request.IsCompleted ? DateTimeOffset.UtcNow : null,
        };

        dbContext.GoalMilestones.Add(milestone);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        return MapMilestoneDto(milestone);
    }

    public async Task<GoalMilestoneDto?> UpdateMilestoneAsync(
        Guid userId,
        Guid goalId,
        Guid milestoneId,
        UpsertGoalMilestoneRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var milestone = await dbContext
            .GoalMilestones.Include(m => m.Goal)
            .FirstOrDefaultAsync(m => m.Id == milestoneId && m.GoalId == goalId, cancellationToken);

        if (milestone is null)
        {
            return null;
        }

        if (milestone.Goal.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to update this milestone.");
        }

        var title = request.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException(
                "Milestone title is required.",
                "Invalid milestone"
            );
        }

        var previousTitle = milestone.Title;

        milestone.Title = title;
        milestone.Notes = TrimOrNull(request.Notes);
        milestone.DueDate = request.DueDate;
        milestone.EstimatedMinutes = request.EstimatedMinutes;
        milestone.SortOrder = request.SortOrder;

        var wasCompleted = milestone.IsCompleted;
        if (milestone.IsCompleted != request.IsCompleted)
        {
            milestone.IsCompleted = request.IsCompleted;
            milestone.CompletedAtUtc = request.IsCompleted ? DateTimeOffset.UtcNow : null;
        }

        var completedBlocksUpdated =
            !wasCompleted
            && milestone.IsCompleted
            && await MarkMilestoneBlocksCompletedAsync(userId, milestone.Id, cancellationToken);

        var renamedBlocks = await PropagateMilestoneRenameToBlocksAsync(
            userId,
            milestone,
            previousTitle,
            title,
            cancellationToken
        );
        if (renamedBlocks.Count > 0)
        {
            await calendarEventSyncer.SyncBlocksAsync(userId, renamedBlocks, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        if (renamedBlocks.Count > 0 || completedBlocksUpdated)
        {
            await realtimeNotifier.NotifyUserAsync(
                userId,
                CoachRealtimeEvents.ScheduleUpdated,
                new
                {
                    Reason = renamedBlocks.Count > 0 ? "MilestoneRenamed" : "MilestoneCompleted",
                    GoalId = goalId,
                    MilestoneId = milestoneId,
                },
                cancellationToken
            );
        }

        return MapMilestoneDto(milestone);
    }

    private async Task<List<ScheduledBlock>> GetActiveSyncedBlocksForGoalReminderAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken
    )
    {
        var inheritingRoutineIds = await dbContext
            .Habits.AsNoTracking()
            .Where(h =>
                h.UserId == userId
                && !h.IsArchived
                && h.GoalId == goalId
                && h.CalendarReminderMode == null
                && h.RoutineStackId != null
            )
            .Select(h => h.RoutineStackId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        return await dbContext
            .ScheduledBlocks.Where(b =>
                b.UserId == userId
                && b.ExternalGoogleEventId != null
                && b.ExternalGoogleEventId != ""
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
                && (
                    (b.GoalMilestoneId != null && b.GoalMilestone!.GoalId == goalId)
                    || (
                        b.HabitId != null
                        && b.Habit!.GoalId == goalId
                        && b.Habit.CalendarReminderMode == null
                    )
                    || (
                        b.RoutineStackId != null
                        && inheritingRoutineIds.Contains(b.RoutineStackId.Value)
                    )
                )
            )
            .ToListAsync(cancellationToken);
    }

    private async Task<List<ScheduledBlock>> PropagateGoalRenameToBlocksAsync(
        Guid userId,
        Guid goalId,
        string previousTitle,
        string newTitle,
        CancellationToken cancellationToken
    )
    {
        if (string.Equals(previousTitle, newTitle, StringComparison.Ordinal))
        {
            return [];
        }

        var activeMilestoneBlocks = await dbContext
            .ScheduledBlocks.Include(b => b.GoalMilestone)
            .Where(b =>
                b.UserId == userId
                && b.GoalMilestoneId != null
                && b.GoalMilestone!.GoalId == goalId
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToListAsync(cancellationToken);

        List<ScheduledBlock> renamed = [];
        foreach (var block in activeMilestoneBlocks)
        {
            var msTitle = block.GoalMilestone!.Title;
            var expectedOldTitle = $"{previousTitle}: {msTitle}";
            if (string.Equals(block.Title, expectedOldTitle, StringComparison.Ordinal))
            {
                block.Title = $"{newTitle}: {msTitle}";
                renamed.Add(block);
            }
        }

        return renamed;
    }

    private async Task<List<ScheduledBlock>> PropagateMilestoneRenameToBlocksAsync(
        Guid userId,
        GoalMilestone milestone,
        string previousTitle,
        string newTitle,
        CancellationToken cancellationToken
    )
    {
        if (string.Equals(previousTitle, newTitle, StringComparison.Ordinal))
        {
            return [];
        }

        var activeBlocks = await dbContext
            .ScheduledBlocks.Where(b =>
                b.UserId == userId
                && b.GoalMilestoneId == milestone.Id
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToListAsync(cancellationToken);

        var goalTitle = milestone.Goal.Title;
        var expectedOldFormatted = $"{goalTitle}: {previousTitle}";
        var newFormatted = $"{goalTitle}: {newTitle}";

        List<ScheduledBlock> renamed = [];
        foreach (var block in activeBlocks)
        {
            if (string.Equals(block.Title, expectedOldFormatted, StringComparison.Ordinal))
            {
                block.Title = newFormatted;
                renamed.Add(block);
            }
            else if (string.Equals(block.Title, previousTitle, StringComparison.Ordinal))
            {
                block.Title = newTitle;
                renamed.Add(block);
            }
        }

        return renamed;
    }

    public async Task<GoalMilestoneDto?> ToggleMilestoneAsync(
        Guid userId,
        Guid milestoneId,
        bool? isCompleted = null,
        CancellationToken cancellationToken = default
    )
    {
        var milestone = await dbContext
            .GoalMilestones.Include(m => m.Goal)
            .FirstOrDefaultAsync(m => m.Id == milestoneId, cancellationToken);

        if (milestone is null)
        {
            return null;
        }

        if (milestone.Goal.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to update this milestone.");
        }

        var wasCompleted = milestone.IsCompleted;
        var next = isCompleted ?? !milestone.IsCompleted;
        milestone.IsCompleted = next;
        milestone.CompletedAtUtc = next ? DateTimeOffset.UtcNow : null;

        var completedBlocksUpdated =
            !wasCompleted
            && next
            && await MarkMilestoneBlocksCompletedAsync(userId, milestone.Id, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.GoalChanged,
            new { Id = milestone.GoalId },
            cancellationToken
        );

        if (completedBlocksUpdated)
        {
            await realtimeNotifier.NotifyUserAsync(
                userId,
                CoachRealtimeEvents.ScheduleUpdated,
                new
                {
                    Reason = "MilestoneCompleted",
                    GoalId = milestone.GoalId,
                    MilestoneId = milestone.Id,
                },
                cancellationToken
            );
        }

        return MapMilestoneDto(milestone);
    }

    private async Task<bool> MarkMilestoneBlocksCompletedAsync(
        Guid userId,
        Guid milestoneId,
        CancellationToken cancellationToken
    )
    {
        var activeBlocks = await dbContext
            .ScheduledBlocks.Where(b =>
                b.UserId == userId
                && b.GoalMilestoneId == milestoneId
                && b.Status != ScheduledBlockStatus.Completed
                && b.Status != ScheduledBlockStatus.Skipped
            )
            .ToListAsync(cancellationToken);

        if (activeBlocks.Count == 0)
        {
            return false;
        }

        foreach (var block in activeBlocks)
        {
            block.Status = ScheduledBlockStatus.Completed;
            block.HasConflict = false;
            block.ConflictReason = null;
        }

        return true;
    }

    public async Task<bool> DeleteMilestoneAsync(
        Guid userId,
        Guid goalId,
        Guid milestoneId,
        CancellationToken cancellationToken = default
    )
    {
        var milestone = await dbContext
            .GoalMilestones.Include(m => m.Goal)
            .FirstOrDefaultAsync(m => m.Id == milestoneId && m.GoalId == goalId, cancellationToken);

        if (milestone is null)
        {
            return false;
        }

        if (milestone.Goal.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to delete this milestone.");
        }

        var msBlocks = await dbContext
            .ScheduledBlocks.Where(b => b.GoalMilestoneId == milestoneId)
            .ToListAsync(cancellationToken);
        foreach (var b in msBlocks)
        {
            b.GoalMilestoneId = null;
        }

        dbContext.GoalMilestones.Remove(milestone);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        return true;
    }

    private async Task ValidateLifeAreaOwnershipAsync(
        Guid userId,
        Guid? lifeAreaId,
        CancellationToken cancellationToken
    )
    {
        if (!lifeAreaId.HasValue)
        {
            return;
        }

        var area = await dbContext
            .LifeAreas.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == lifeAreaId.Value, cancellationToken);

        if (area is null)
        {
            throw new DomainValidationException(
                "Selected life area was not found.",
                "Invalid life area"
            );
        }

        if (area.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to use this life area.");
        }
    }

    private async Task<IReadOnlyList<GoalDto>> MapGoalsAsync(
        Guid userId,
        IReadOnlyList<Goal> goals,
        CancellationToken cancellationToken
    )
    {
        if (goals.Count == 0)
        {
            return [];
        }

        var goalIds = goals.Select(g => g.Id).ToList();
        var today = await preferencesService.GetUserLocalDateAsync(
            userId,
            cancellationToken: cancellationToken
        );
        var minLogDate = today.AddDays(-365);

        var habits = await dbContext
            .Habits.AsNoTracking()
            .Where(h =>
                h.UserId == userId
                && h.GoalId != null
                && goalIds.Contains(h.GoalId.Value)
                && !h.IsArchived
            )
            .OrderBy(h => h.Title)
            .ToListAsync(cancellationToken);

        var habitIds = habits.Select(h => h.Id).ToList();
        var logs =
            habitIds.Count == 0
                ? []
                : await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l => habitIds.Contains(l.HabitId) && l.LocalDate >= minLogDate)
                    .ToListAsync(cancellationToken);

        var passes =
            habitIds.Count == 0
                ? []
                : await dbContext
                    .VacationPasses.AsNoTracking()
                    .Include(v => v.Habits)
                    .Where(v => v.UserId == userId)
                    .ToListAsync(cancellationToken);

        var logsByHabit = logs.GroupBy(l => l.HabitId).ToDictionary(g => g.Key, g => g.ToList());
        var habitsByGoal = new Dictionary<Guid, List<GoalLinkedHabitSummaryDto>>();

        foreach (var h in habits)
        {
            var hLogs = logsByHabit.GetValueOrDefault(h.Id) ?? [];
            var snap = CoachServiceHelpers.EvaluateHabitSnapshot(h, hLogs, passes, today);
            var gid = h.GoalId!.Value;
            if (!habitsByGoal.TryGetValue(gid, out var list))
            {
                list = [];
                habitsByGoal[gid] = list;
            }

            list.Add(
                new GoalLinkedHabitSummaryDto(
                    h.Id,
                    h.Title,
                    h.Kind,
                    snap.Rolling30DayConsistency,
                    snap.HabitStrength,
                    snap.CurrentStreak
                )
            );
        }

        return goals
            .Select(g =>
            {
                var milestones = g
                    .Milestones.OrderBy(m => m.SortOrder)
                    .ThenBy(m => m.DueDate)
                    .Select(MapMilestoneDto)
                    .ToList();
                var linkedHabits = habitsByGoal.GetValueOrDefault(g.Id) ?? [];
                var completedMilestones = milestones.Count(m => m.IsCompleted);
                var progress = ComputeGoalProgressPercent(g, milestones, linkedHabits);

                return new GoalDto(
                    g.Id,
                    g.LifeAreaId,
                    g.LifeArea?.Name,
                    g.LifeArea?.IconName,
                    g.LifeArea?.ColorToken,
                    g.Title,
                    g.Description,
                    g.WhyStatement,
                    g.Status,
                    g.TargetDate,
                    g.TargetValue,
                    g.TargetUnit,
                    g.CurrentValue,
                    g.SortOrder,
                    milestones.Count,
                    completedMilestones,
                    progress,
                    milestones,
                    linkedHabits,
                    g.CreatedAt,
                    g.ModifiedAt,
                    g.CalendarConflictMode,
                    DeserializeConflictCalendarIds(g.ConflictCalendarIdsJson),
                    g.CalendarReminderMode,
                    g.CalendarReminderMinutes
                );
            })
            .ToList();
    }

    private static double ComputeGoalProgressPercent(
        Goal goal,
        IReadOnlyList<GoalMilestoneDto> milestones,
        IReadOnlyList<GoalLinkedHabitSummaryDto> linkedHabits
    )
    {
        if (goal.Status == GoalStatus.Completed)
        {
            return 100.0;
        }

        if (goal.TargetValue.HasValue && goal.TargetValue.Value > 0m)
        {
            var current = goal.CurrentValue ?? 0m;
            return Math.Round(
                Math.Clamp((double)(current / goal.TargetValue.Value) * 100.0, 0, 100),
                1
            );
        }

        if (milestones.Count > 0)
        {
            var completed = milestones.Count(m => m.IsCompleted);
            return Math.Round((double)completed / milestones.Count * 100.0, 1);
        }

        if (linkedHabits.Count > 0)
        {
            return Math.Round(linkedHabits.Average(h => h.Consistency30Day), 1);
        }

        return 0.0;
    }

    private static GoalMilestoneDto MapMilestoneDto(GoalMilestone m) =>
        new(
            m.Id,
            m.GoalId,
            m.Title,
            m.Notes,
            m.DueDate,
            m.EstimatedMinutes,
            m.SortOrder,
            m.IsCompleted,
            m.CompletedAtUtc,
            m.CreatedAt,
            m.ModifiedAt
        );

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? SerializeConflictCalendarIds(
        GoalCalendarScopeMode mode,
        IReadOnlyList<string>? ids
    )
    {
        if (mode == GoalCalendarScopeMode.Default || ids is null || ids.Count == 0)
        {
            return null;
        }

        var cleaned = ids.Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(50)
            .ToList();

        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned);
    }

    private static IReadOnlyList<string> DeserializeConflictCalendarIds(string? json)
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
}
