using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

internal static class BlockCalendarReminderLoader
{
    public static async Task<Dictionary<Guid, GoogleCalendarEventReminder>> ResolveForBlocksAsync(
        AppDbContext dbContext,
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    )
    {
        var result = new Dictionary<Guid, GoogleCalendarEventReminder>(blocks.Count);
        if (blocks.Count == 0)
        {
            return result;
        }

        var habitIds = blocks
            .Where(b => b.HabitId.HasValue)
            .Select(b => b.HabitId!.Value)
            .Distinct()
            .ToList();
        var milestoneIds = blocks
            .Where(b => b.GoalMilestoneId.HasValue)
            .Select(b => b.GoalMilestoneId!.Value)
            .Distinct()
            .ToList();
        var routineStackIds = blocks
            .Where(b => b.RoutineStackId.HasValue)
            .Select(b => b.RoutineStackId!.Value)
            .Distinct()
            .ToList();

        var habitsById =
            habitIds.Count == 0
                ? new Dictionary<Guid, Habit>()
                : await dbContext
                    .Habits.AsNoTracking()
                    .Include(h => h.Goal)
                    .Where(h => h.UserId == userId && habitIds.Contains(h.Id))
                    .ToDictionaryAsync(h => h.Id, cancellationToken);

        var milestonesById =
            milestoneIds.Count == 0
                ? new Dictionary<Guid, GoalMilestone>()
                : await dbContext
                    .GoalMilestones.AsNoTracking()
                    .Include(m => m.Goal)
                    .Where(m => m.Goal.UserId == userId && milestoneIds.Contains(m.Id))
                    .ToDictionaryAsync(m => m.Id, cancellationToken);

        var routineMembersById = new Dictionary<Guid, List<Habit>>();
        if (routineStackIds.Count > 0)
        {
            var routineMembers = await dbContext
                .Habits.AsNoTracking()
                .Include(h => h.Goal)
                .Where(h =>
                    h.UserId == userId
                    && !h.IsArchived
                    && h.RoutineStackId.HasValue
                    && routineStackIds.Contains(h.RoutineStackId.Value)
                )
                .ToListAsync(cancellationToken);

            foreach (var member in routineMembers)
            {
                var stackId = member.RoutineStackId!.Value;
                if (!routineMembersById.TryGetValue(stackId, out var list))
                {
                    list = [];
                    routineMembersById[stackId] = list;
                }
                list.Add(member);
            }
        }

        foreach (var block in blocks)
        {
            if (
                block.HabitId.HasValue && habitsById.TryGetValue(block.HabitId.Value, out var habit)
            )
            {
                result[block.Id] = CalendarReminderResolver.ResolveForHabit(
                    habit.CalendarReminderMode,
                    habit.CalendarReminderMinutes,
                    habit.Goal?.CalendarReminderMode,
                    habit.Goal?.CalendarReminderMinutes
                );
            }
            else if (
                block.GoalMilestoneId.HasValue
                && milestonesById.TryGetValue(block.GoalMilestoneId.Value, out var milestone)
            )
            {
                result[block.Id] = CalendarReminderResolver.ResolveForGoal(
                    milestone.Goal.CalendarReminderMode,
                    milestone.Goal.CalendarReminderMinutes
                );
            }
            else if (
                block.RoutineStackId.HasValue
                && routineMembersById.TryGetValue(block.RoutineStackId.Value, out var members)
                && members.Count > 0
            )
            {
                result[block.Id] = CalendarReminderResolver.ResolveForRoutineMembers(
                    members.Select(m =>
                        (
                            m.CalendarReminderMode,
                            m.CalendarReminderMinutes,
                            m.Goal?.CalendarReminderMode,
                            m.Goal?.CalendarReminderMinutes
                        )
                    )
                );
            }
            else
            {
                result[block.Id] = GoogleCalendarEventReminder.CalendarDefault;
            }
        }

        return result;
    }
}
