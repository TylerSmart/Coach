using System.Text.Json;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class GoalService(
    AppDbContext dbContext,
    ICoachPreferencesService preferencesService,
    INotificationService notificationService,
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
            .Include(g => g.User)
            .Include(g => g.LifeArea)
            .Include(g => g.Milestones.OrderBy(m => m.SortOrder).ThenBy(m => m.DueDate))
            .Include(g => g.Shares)
                .ThenInclude(s => s.User)
            .Where(g =>
                g.UserId == userId
                || g.Shares.Any(s => s.UserId == userId && s.Status == ShareStatus.Accepted)
            );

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
            query = query.Where(g => g.UserId == userId && g.LifeAreaId == lifeAreaId.Value);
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
            .Include(g => g.User)
            .Include(g => g.LifeArea)
            .Include(g => g.Milestones.OrderBy(m => m.SortOrder).ThenBy(m => m.DueDate))
            .Include(g => g.Shares)
                .ThenInclude(s => s.User)
            .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken);

        if (goal is null)
        {
            return null;
        }

        if (
            goal.UserId != userId
            && !goal.Shares.Any(s => s.UserId == userId && s.Status == ShareStatus.Accepted)
        )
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
        var (targetCalendarId, targetCalendarName) =
            await calendarEventSyncer.ValidateAndResolveTargetCalendarAsync(
                userId,
                request.TargetCalendarId,
                cancellationToken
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
            TargetCalendarId = targetCalendarId,
            TargetCalendarName = targetCalendarName,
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

        var entity = await dbContext
            .Goals.Include(g => g.Shares)
            .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken);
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
            throw new ForbiddenException("You do not have permission to update this goal.");
        }

        var title = request.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException("Goal title is required.", "Invalid goal");
        }

        var previousTitle = entity.Title;
        var previousReminderMode = entity.CalendarReminderMode;
        var previousReminderMinutes = entity.CalendarReminderMinutes;

        entity.Title = title;
        entity.Description = TrimOrNull(request.Description);
        entity.WhyStatement = TrimOrNull(request.WhyStatement);
        entity.Status = request.Status;
        entity.TargetDate = request.TargetDate;
        entity.TargetValue = request.TargetValue;
        entity.TargetUnit = TrimOrNull(request.TargetUnit);
        entity.CurrentValue = request.CurrentValue;
        entity.SortOrder = request.SortOrder;

        var reminderChanged = false;
        var targetCalendarChanged = false;
        if (isOwner)
        {
            await ValidateLifeAreaOwnershipAsync(userId, request.LifeAreaId, cancellationToken);
            var reminderMinutes = CoachServiceHelpers.NormalizeCalendarReminderMinutes(
                request.CalendarReminderMode,
                request.CalendarReminderMinutes
            );
            var (resolvedCalId, resolvedCalName) =
                await calendarEventSyncer.ValidateAndResolveTargetCalendarAsync(
                    userId,
                    request.TargetCalendarId,
                    cancellationToken
                );

            targetCalendarChanged = !string.Equals(
                entity.TargetCalendarId,
                resolvedCalId,
                StringComparison.Ordinal
            );

            entity.LifeAreaId = request.LifeAreaId;
            entity.CalendarConflictMode = request.CalendarConflictMode;
            entity.ConflictCalendarIdsJson = SerializeConflictCalendarIds(
                request.CalendarConflictMode,
                request.ConflictCalendarIds
            );
            entity.CalendarReminderMode = request.CalendarReminderMode;
            entity.CalendarReminderMinutes = reminderMinutes;
            entity.TargetCalendarId = resolvedCalId;
            entity.TargetCalendarName = resolvedCalName;

            reminderChanged =
                previousReminderMode != entity.CalendarReminderMode
                || previousReminderMinutes != entity.CalendarReminderMinutes;
        }
        else
        {
            var collabShare = entity.Shares.First(s =>
                s.UserId == userId
                && s.Status == ShareStatus.Accepted
                && s.Role == ShareRole.Collaborator
            );
            var (resolvedCalId, resolvedCalName) =
                await calendarEventSyncer.ValidateAndResolveTargetCalendarAsync(
                    userId,
                    request.TargetCalendarId,
                    cancellationToken
                );
            targetCalendarChanged = !string.Equals(
                collabShare.TargetCalendarId,
                resolvedCalId,
                StringComparison.Ordinal
            );
            collabShare.TargetCalendarId = resolvedCalId;
            collabShare.TargetCalendarName = resolvedCalName;
        }

        var renamedBlocks = await PropagateGoalRenameToBlocksAsync(
            entity.UserId,
            entity.Id,
            previousTitle,
            title,
            cancellationToken
        );

        var blocksToSync = new List<ScheduledBlock>(renamedBlocks);
        if (isOwner && (reminderChanged || targetCalendarChanged))
        {
            var goalBlocks = await GetActiveSyncedBlocksForGoalSyncAsync(
                userId,
                entity.Id,
                includeAllLinkedHabitsAndRoutines: targetCalendarChanged,
                cancellationToken
            );
            var existingIds = blocksToSync.Select(b => b.Id).ToHashSet();
            foreach (var b in goalBlocks)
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
            collaboratorBlocksToSync = await GetActiveSyncedBlocksForGoalSyncAsync(
                userId,
                entity.Id,
                includeAllLinkedHabitsAndRoutines: true,
                cancellationToken
            );
        }

        // Save first so BlockCalendarReminderLoader (AsNoTracking) observes the updated Goal settings.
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

        var recipients = GetGoalParticipantIds(entity);
        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.GoalChanged,
            new { entity.Id },
            cancellationToken
        );

        if (renamedBlocks.Count > 0 || reminderChanged || targetCalendarChanged)
        {
            await realtimeNotifier.NotifyUsersAsync(
                recipients,
                CoachRealtimeEvents.ScheduleUpdated,
                new
                {
                    Reason = targetCalendarChanged ? "GoalTargetCalendarUpdated"
                    : renamedBlocks.Count > 0 ? "GoalRenamed"
                    : "GoalReminderUpdated",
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
        var entity = await dbContext
            .Goals.Include(g => g.Shares)
            .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken);
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to delete this goal.");
        }

        var recipients = GetGoalParticipantIds(entity);

        if (entity.Shares.Count > 0)
        {
            dbContext.GoalShares.RemoveRange(entity.Shares);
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

        await realtimeNotifier.NotifyUsersAsync(
            recipients,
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
            await dbContext
                .Goals.Include(g => g.Shares)
                .FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken)
            ?? throw new NotFoundException($"Goal '{goalId}' was not found.");

        if (!CanCollaborateOnGoal(goal, userId))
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

        await realtimeNotifier.NotifyUsersAsync(
            GetGoalParticipantIds(goal),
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
                .ThenInclude(g => g.Shares)
            .FirstOrDefaultAsync(m => m.Id == milestoneId && m.GoalId == goalId, cancellationToken);

        if (milestone is null)
        {
            return null;
        }

        if (!CanCollaborateOnGoal(milestone.Goal, userId))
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
            && await MarkMilestoneBlocksCompletedAsync(milestone.Id, cancellationToken);

        var renamedBlocks = await PropagateMilestoneRenameToBlocksAsync(
            milestone.Goal.UserId,
            milestone,
            previousTitle,
            title,
            cancellationToken
        );
        if (renamedBlocks.Count > 0)
        {
            await calendarEventSyncer.SyncBlocksAsync(
                milestone.Goal.UserId,
                renamedBlocks,
                cancellationToken
            );
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var recipients = GetGoalParticipantIds(milestone.Goal);
        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        if (!wasCompleted && milestone.IsCompleted)
        {
            await NotifyMilestoneCompletedAsync(userId, milestone, cancellationToken);
        }

        if (renamedBlocks.Count > 0 || completedBlocksUpdated)
        {
            await realtimeNotifier.NotifyUsersAsync(
                recipients,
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

    private async Task<List<ScheduledBlock>> GetActiveSyncedBlocksForGoalSyncAsync(
        Guid userId,
        Guid goalId,
        bool includeAllLinkedHabitsAndRoutines,
        CancellationToken cancellationToken
    )
    {
        var routineIds = await dbContext
            .Habits.AsNoTracking()
            .Where(h =>
                h.UserId == userId
                && !h.IsArchived
                && h.GoalId == goalId
                && (includeAllLinkedHabitsAndRoutines || h.CalendarReminderMode == null)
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
                        && (
                            includeAllLinkedHabitsAndRoutines
                            || b.Habit.CalendarReminderMode == null
                        )
                    )
                    || (b.RoutineStackId != null && routineIds.Contains(b.RoutineStackId.Value))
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
                .ThenInclude(g => g.Shares)
            .FirstOrDefaultAsync(m => m.Id == milestoneId, cancellationToken);

        if (milestone is null)
        {
            return null;
        }

        if (!CanCollaborateOnGoal(milestone.Goal, userId))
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
            && await MarkMilestoneBlocksCompletedAsync(milestone.Id, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        var recipients = GetGoalParticipantIds(milestone.Goal);
        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.GoalChanged,
            new { Id = milestone.GoalId },
            cancellationToken
        );

        if (!wasCompleted && next)
        {
            await NotifyMilestoneCompletedAsync(userId, milestone, cancellationToken);
        }

        if (completedBlocksUpdated)
        {
            await realtimeNotifier.NotifyUsersAsync(
                recipients,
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
        Guid milestoneId,
        CancellationToken cancellationToken
    )
    {
        var activeBlocks = await dbContext
            .ScheduledBlocks.Where(b =>
                b.GoalMilestoneId == milestoneId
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
                .ThenInclude(g => g.Shares)
            .FirstOrDefaultAsync(m => m.Id == milestoneId && m.GoalId == goalId, cancellationToken);

        if (milestone is null)
        {
            return false;
        }

        if (!CanCollaborateOnGoal(milestone.Goal, userId))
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

        var recipients = GetGoalParticipantIds(milestone.Goal);
        dbContext.GoalMilestones.Remove(milestone);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUsersAsync(
            recipients,
            CoachRealtimeEvents.GoalChanged,
            new { Id = goalId },
            cancellationToken
        );

        return true;
    }

    private static bool CanCollaborateOnGoal(Goal goal, Guid userId) =>
        goal.UserId == userId
        || goal.Shares.Any(s =>
            s.UserId == userId
            && s.Status == ShareStatus.Accepted
            && s.Role == ShareRole.Collaborator
        );

    private static List<Guid> GetGoalParticipantIds(Goal goal) =>
        goal
            .Shares.Where(s => s.Status == ShareStatus.Accepted)
            .Select(s => s.UserId)
            .Append(goal.UserId)
            .Distinct()
            .ToList();

    private async Task NotifyMilestoneCompletedAsync(
        Guid actorUserId,
        GoalMilestone milestone,
        CancellationToken cancellationToken
    )
    {
        var otherParticipants = milestone
            .Goal.Shares.Where(s => s.Status == ShareStatus.Accepted)
            .Select(s => s.UserId)
            .Append(milestone.Goal.UserId)
            .Where(id => id != actorUserId)
            .Distinct()
            .ToList();

        if (otherParticipants.Count == 0)
        {
            return;
        }

        var actor = await dbContext
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == actorUserId, cancellationToken);
        var actorName = actor?.Username ?? "A collaborator";

        foreach (var recipientId in otherParticipants)
        {
            await notificationService.NotifyAsync(
                new CreateNotificationInput(
                    UserId: recipientId,
                    Type: NotificationType.TaskActivity,
                    Title: $"{actorName} completed a milestone",
                    Body: $"\"{milestone.Title}\" on \"{milestone.Goal.Title}\"",
                    ActionUrl: "/goals",
                    DeduplicationKey: $"milestone-done-{milestone.Id:N}-{recipientId:N}-{Guid.NewGuid():N}",
                    BridgeToWebPush: true
                ),
                cancellationToken
            );
        }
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
            .Include(h => h.Shares)
            .Where(h =>
                h.GoalId != null
                && goalIds.Contains(h.GoalId.Value)
                && !h.IsArchived
                && (
                    h.UserId == userId
                    || h.Shares.Any(s => s.UserId == userId && s.Status == ShareStatus.Accepted)
                )
            )
            .OrderBy(h => h.Title)
            .ToListAsync(cancellationToken);

        var habitIds = habits.Select(h => h.Id).ToList();
        var logOwnerIds = habits.SelectMany(h => new[] { userId, h.UserId }).Distinct().ToList();

        var logs =
            habitIds.Count == 0
                ? []
                : await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        habitIds.Contains(l.HabitId)
                        && l.LocalDate >= minLogDate
                        && logOwnerIds.Contains(l.UserId)
                    )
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
            var hAccessRole =
                h.UserId == userId ? ShareAccessRole.Owner
                : h.Shares.Any(s =>
                    s.UserId == userId
                    && s.Status == ShareStatus.Accepted
                    && s.Role == ShareRole.Collaborator
                )
                    ? ShareAccessRole.Collaborator
                : ShareAccessRole.Viewer;
            var hLogs = CoachServiceHelpers.SelectLogsForHabit(
                h,
                userId,
                hAccessRole,
                logsByHabit.GetValueOrDefault(h.Id) ?? []
            );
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
                var isOwner = g.UserId == userId;
                var userShare = g.Shares.FirstOrDefault(s =>
                    s.UserId == userId && s.Status == ShareStatus.Accepted
                );
                var accessRole =
                    isOwner ? ShareAccessRole.Owner
                    : userShare?.Role == ShareRole.Collaborator ? ShareAccessRole.Collaborator
                    : ShareAccessRole.Viewer;
                var visibleMembers = (
                    isOwner ? g.Shares : g.Shares.Where(s => s.Status == ShareStatus.Accepted)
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
                var acceptedCount = g.Shares.Count(s => s.Status == ShareStatus.Accepted);
                var isShared = acceptedCount > 0 || !isOwner;

                var milestones = g
                    .Milestones.OrderBy(m => m.SortOrder)
                    .ThenBy(m => m.DueDate)
                    .Select(MapMilestoneDto)
                    .ToList();
                var linkedHabits = habitsByGoal.GetValueOrDefault(g.Id) ?? [];
                var completedMilestones = milestones.Count(m => m.IsCompleted);
                var progress = ComputeGoalProgressPercent(g, milestones, linkedHabits);

                var targetCalendarId =
                    isOwner ? g.TargetCalendarId
                    : accessRole == ShareAccessRole.Collaborator ? userShare?.TargetCalendarId
                    : null;
                var targetCalendarName =
                    isOwner ? g.TargetCalendarName
                    : accessRole == ShareAccessRole.Collaborator ? userShare?.TargetCalendarName
                    : null;

                return new GoalDto(
                    g.Id,
                    isOwner ? g.LifeAreaId : null,
                    isOwner ? g.LifeArea?.Name : null,
                    isOwner ? g.LifeArea?.IconName : null,
                    isOwner ? g.LifeArea?.ColorToken : null,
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
                    isOwner ? g.CalendarConflictMode : GoalCalendarScopeMode.Default,
                    isOwner ? DeserializeConflictCalendarIds(g.ConflictCalendarIdsJson) : [],
                    isOwner ? g.CalendarReminderMode : CalendarReminderMode.Default,
                    isOwner ? g.CalendarReminderMinutes : null,
                    accessRole,
                    g.User?.Username,
                    isShared,
                    acceptedCount,
                    visibleMembers,
                    targetCalendarId,
                    targetCalendarName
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
