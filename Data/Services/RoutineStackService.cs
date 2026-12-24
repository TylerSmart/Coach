using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class RoutineStackService(
    AppDbContext dbContext,
    ICoachRealtimeNotifier realtimeNotifier,
    ICoachCalendarEventSyncer calendarEventSyncer
) : IRoutineStackService
{
    public async Task<IReadOnlyList<RoutineStackDto>> GetAllAsync(
        Guid userId,
        bool includeArchived = false,
        CancellationToken cancellationToken = default
    )
    {
        var stacks = await dbContext
            .RoutineStacks.AsNoTracking()
            .Include(r => r.Habits.Where(h => !h.IsArchived).OrderBy(h => h.RoutineOrder))
            .Where(r => r.UserId == userId && (includeArchived || !r.IsArchived))
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Name)
            .ToListAsync(cancellationToken);

        return stacks.Select(MapDto).ToList();
    }

    public async Task<RoutineStackDto?> GetByIdAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var stack = await dbContext
            .RoutineStacks.AsNoTracking()
            .Include(r => r.Habits.Where(h => !h.IsArchived).OrderBy(h => h.RoutineOrder))
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

        if (stack is null)
        {
            return null;
        }

        if (stack.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to view this routine stack.");
        }

        return MapDto(stack);
    }

    public async Task<RoutineStackDto> CreateAsync(
        Guid userId,
        UpsertRoutineStackRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException(
                "Routine stack name is required.",
                "Invalid routine stack"
            );
        }

        var winStart = CoachServiceHelpers.NormalizeOptionalTime(
            request.PreferredWindowStartLocal,
            nameof(request.PreferredWindowStartLocal)
        );
        var winEnd = CoachServiceHelpers.NormalizeOptionalTime(
            request.PreferredWindowEndLocal,
            nameof(request.PreferredWindowEndLocal)
        );

        var entity = new RoutineStack
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? null
                : request.Description.Trim(),
            PreferredWindowStartLocal = winStart,
            PreferredWindowEndLocal = winEnd,
            ScheduleAsSingleBlock = request.ScheduleAsSingleBlock,
            IsArchived = request.IsArchived,
            SortOrder = request.SortOrder,
        };

        dbContext.RoutineStacks.Add(entity);

        if (request.OrderedHabitIds is { Count: > 0 })
        {
            await AssignHabitsAsync(userId, entity.Id, request.OrderedHabitIds, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.RoutineChanged,
            new { entity.Id },
            cancellationToken
        );

        return (await GetByIdAsync(userId, entity.Id, cancellationToken))!;
    }

    public async Task<RoutineStackDto?> UpdateAsync(
        Guid userId,
        Guid id,
        UpsertRoutineStackRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext.RoutineStacks.FirstOrDefaultAsync(
            r => r.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to update this routine stack."
            );
        }

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException(
                "Routine stack name is required.",
                "Invalid routine stack"
            );
        }

        var previousName = entity.Name;

        entity.Name = name;
        entity.Description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        entity.PreferredWindowStartLocal = CoachServiceHelpers.NormalizeOptionalTime(
            request.PreferredWindowStartLocal,
            nameof(request.PreferredWindowStartLocal)
        );
        entity.PreferredWindowEndLocal = CoachServiceHelpers.NormalizeOptionalTime(
            request.PreferredWindowEndLocal,
            nameof(request.PreferredWindowEndLocal)
        );
        entity.ScheduleAsSingleBlock = request.ScheduleAsSingleBlock;
        entity.IsArchived = request.IsArchived;
        entity.SortOrder = request.SortOrder;

        var membersChanged = request.OrderedHabitIds is not null;
        if (membersChanged)
        {
            await AssignHabitsAsync(userId, entity.Id, request.OrderedHabitIds!, cancellationToken);
        }

        var nameChanged = !string.Equals(previousName, name, StringComparison.Ordinal);
        List<ScheduledBlock> renamedBlocks = [];
        List<ScheduledBlock> blocksToSync = [];
        if (nameChanged || membersChanged)
        {
            var activeBlocks = await dbContext
                .ScheduledBlocks.Where(b =>
                    b.UserId == userId
                    && b.RoutineStackId == entity.Id
                    && b.Status != ScheduledBlockStatus.Completed
                    && b.Status != ScheduledBlockStatus.Skipped
                )
                .ToListAsync(cancellationToken);

            foreach (var block in activeBlocks)
            {
                if (
                    nameChanged
                    && string.Equals(block.Title, previousName, StringComparison.Ordinal)
                )
                {
                    block.Title = name;
                    renamedBlocks.Add(block);
                }

                if (!string.IsNullOrWhiteSpace(block.ExternalGoogleEventId))
                {
                    blocksToSync.Add(block);
                }
            }
        }

        // Save first so BlockCalendarReminderLoader (AsNoTracking) observes updated routine membership.
        await dbContext.SaveChangesAsync(cancellationToken);

        if (blocksToSync.Count > 0)
        {
            await calendarEventSyncer.SyncBlocksAsync(userId, blocksToSync, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.RoutineChanged,
            new { entity.Id },
            cancellationToken
        );

        if (renamedBlocks.Count > 0)
        {
            await realtimeNotifier.NotifyUserAsync(
                userId,
                CoachRealtimeEvents.ScheduleUpdated,
                new { Reason = "RoutineRenamed", RoutineStackId = entity.Id },
                cancellationToken
            );
        }

        return await GetByIdAsync(userId, entity.Id, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.RoutineStacks.FirstOrDefaultAsync(
            r => r.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to delete this routine stack."
            );
        }

        var members = await dbContext
            .Habits.Where(h => h.RoutineStackId == id)
            .ToListAsync(cancellationToken);
        foreach (var habit in members)
        {
            habit.RoutineStackId = null;
            habit.RoutineOrder = null;
        }

        var blocks = await dbContext
            .ScheduledBlocks.Where(b => b.RoutineStackId == id)
            .ToListAsync(cancellationToken);
        foreach (var b in blocks)
        {
            b.RoutineStackId = null;
        }

        dbContext.RoutineStacks.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.RoutineChanged,
            new { Id = id },
            cancellationToken
        );

        return true;
    }

    private async Task AssignHabitsAsync(
        Guid userId,
        Guid routineStackId,
        IReadOnlyList<Guid> orderedHabitIds,
        CancellationToken cancellationToken
    )
    {
        var distinctOrdered = orderedHabitIds.Distinct().ToList();

        var existingMembers = await dbContext
            .Habits.Where(h => h.RoutineStackId == routineStackId)
            .ToListAsync(cancellationToken);
        foreach (var member in existingMembers)
        {
            if (!distinctOrdered.Contains(member.Id))
            {
                member.RoutineStackId = null;
                member.RoutineOrder = null;
            }
        }

        if (distinctOrdered.Count == 0)
        {
            return;
        }

        var targetHabits = await dbContext
            .Habits.Where(h => distinctOrdered.Contains(h.Id))
            .ToListAsync(cancellationToken);

        if (targetHabits.Count != distinctOrdered.Count)
        {
            throw new DomainValidationException(
                "One or more selected habits could not be found.",
                "Invalid routine members"
            );
        }

        foreach (var habit in targetHabits)
        {
            if (habit.UserId != userId)
            {
                throw new ForbiddenException(
                    "You do not have permission to add another user's habit to a routine stack."
                );
            }

            habit.RoutineStackId = routineStackId;
            habit.RoutineOrder = distinctOrdered.IndexOf(habit.Id);
        }
    }

    private static RoutineStackDto MapDto(RoutineStack r)
    {
        var items = r
            .Habits.OrderBy(h => h.RoutineOrder ?? int.MaxValue)
            .ThenBy(h => h.Title)
            .Select(
                (h, index) =>
                    new RoutineStackHabitItemDto(
                        h.Id,
                        h.Title,
                        h.Kind,
                        h.RoutineOrder ?? index,
                        h.EstimatedMinutes ?? 15,
                        h.MinimumViableTitle,
                        h.CueText
                    )
            )
            .ToList();

        var totalMinutes = items.Sum(i => i.EstimatedMinutes);
        return new RoutineStackDto(
            r.Id,
            r.Name,
            r.Description,
            r.PreferredWindowStartLocal,
            r.PreferredWindowEndLocal,
            r.ScheduleAsSingleBlock,
            r.IsArchived,
            r.SortOrder,
            totalMinutes,
            items,
            r.CreatedAt,
            r.ModifiedAt
        );
    }
}
