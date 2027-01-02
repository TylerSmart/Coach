using System.Text.Json;
using App.Core.Coach;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

internal sealed record BlockGoogleSyncSpec(
    GoogleCalendarEventReminder Reminder,
    string TargetCalendarId
);

internal static class BlockCalendarReminderLoader
{
    public static async Task<Dictionary<Guid, GoogleCalendarEventReminder>> ResolveForBlocksAsync(
        AppDbContext dbContext,
        Guid userId,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    )
    {
        var specs = await ResolveSyncSpecsCoreAsync(
            dbContext,
            userId,
            conn: null,
            blocks,
            cancellationToken
        );
        return specs.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Reminder);
    }

    public static Task<Dictionary<Guid, BlockGoogleSyncSpec>> ResolveSyncSpecsForBlocksAsync(
        AppDbContext dbContext,
        Guid userId,
        CalendarConnection conn,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken = default
    ) => ResolveSyncSpecsCoreAsync(dbContext, userId, conn, blocks, cancellationToken);

    public static string? ResolveGoalTargetCalendarId(Goal? goal, Guid userId)
    {
        if (goal is null)
        {
            return null;
        }

        if (goal.UserId == userId)
        {
            return string.IsNullOrWhiteSpace(goal.TargetCalendarId)
                ? null
                : goal.TargetCalendarId.Trim();
        }

        var collabShare = goal.Shares.FirstOrDefault(s =>
            s.UserId == userId
            && s.Status == ShareStatus.Accepted
            && s.Role == ShareRole.Collaborator
        );
        return string.IsNullOrWhiteSpace(collabShare?.TargetCalendarId)
            ? null
            : collabShare.TargetCalendarId.Trim();
    }

    public static string? ResolveGoalTargetCalendarName(Goal? goal, Guid userId)
    {
        if (goal is null)
        {
            return null;
        }

        if (goal.UserId == userId)
        {
            return string.IsNullOrWhiteSpace(goal.TargetCalendarId)
                ? null
                : goal.TargetCalendarName;
        }

        var collabShare = goal.Shares.FirstOrDefault(s =>
            s.UserId == userId
            && s.Status == ShareStatus.Accepted
            && s.Role == ShareRole.Collaborator
        );
        return string.IsNullOrWhiteSpace(collabShare?.TargetCalendarId)
            ? null
            : collabShare.TargetCalendarName;
    }

    public static string? ResolveHabitOwnTargetCalendarId(Habit? habit, Guid userId)
    {
        if (habit is null)
        {
            return null;
        }

        if (habit.UserId == userId)
        {
            return string.IsNullOrWhiteSpace(habit.TargetCalendarId)
                ? null
                : habit.TargetCalendarId.Trim();
        }

        var collabShare = habit.Shares.FirstOrDefault(s =>
            s.UserId == userId
            && s.Status == ShareStatus.Accepted
            && s.Role == ShareRole.Collaborator
        );
        return string.IsNullOrWhiteSpace(collabShare?.TargetCalendarId)
            ? null
            : collabShare.TargetCalendarId.Trim();
    }

    public static string? ResolveHabitOwnTargetCalendarName(Habit? habit, Guid userId)
    {
        if (habit is null)
        {
            return null;
        }

        if (habit.UserId == userId)
        {
            return string.IsNullOrWhiteSpace(habit.TargetCalendarId)
                ? null
                : habit.TargetCalendarName;
        }

        var collabShare = habit.Shares.FirstOrDefault(s =>
            s.UserId == userId
            && s.Status == ShareStatus.Accepted
            && s.Role == ShareRole.Collaborator
        );
        return string.IsNullOrWhiteSpace(collabShare?.TargetCalendarId)
            ? null
            : collabShare.TargetCalendarName;
    }

    public static string? ResolveEffectiveHabitTargetCalendarId(Habit? habit, Guid userId) =>
        habit is null
            ? null
            : ResolveHabitOwnTargetCalendarId(habit, userId)
                ?? ResolveGoalTargetCalendarId(habit.Goal, userId);

    public static string? ResolveEffectiveHabitTargetCalendarName(
        Habit? habit,
        Guid userId,
        string? defaultCoachCalendarId = null
    )
    {
        if (habit is null)
        {
            return null;
        }

        var ownId = ResolveHabitOwnTargetCalendarId(habit, userId);
        if (!string.IsNullOrWhiteSpace(ownId))
        {
            if (
                !string.IsNullOrWhiteSpace(defaultCoachCalendarId)
                && string.Equals(ownId, defaultCoachCalendarId, StringComparison.Ordinal)
            )
            {
                return null;
            }

            return ResolveHabitOwnTargetCalendarName(habit, userId);
        }

        return ResolveGoalTargetCalendarName(habit.Goal, userId);
    }

    private static async Task<Dictionary<Guid, BlockGoogleSyncSpec>> ResolveSyncSpecsCoreAsync(
        AppDbContext dbContext,
        Guid userId,
        CalendarConnection? conn,
        IReadOnlyList<ScheduledBlock> blocks,
        CancellationToken cancellationToken
    )
    {
        var result = new Dictionary<Guid, BlockGoogleSyncSpec>(blocks.Count);
        if (blocks.Count == 0)
        {
            return result;
        }

        var defaultCalendarId = conn?.CoachCalendarId ?? string.Empty;
        var availableCalendars = conn is null
            ? []
            : DeserializeAvailableCalendars(conn.AvailableCalendarsJson);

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
                    .Include(h => h.Shares)
                    .Include(h => h.Goal)
                        .ThenInclude(g => g!.Shares)
                    .Where(h => habitIds.Contains(h.Id))
                    .ToDictionaryAsync(h => h.Id, cancellationToken);

        var milestonesById =
            milestoneIds.Count == 0
                ? new Dictionary<Guid, GoalMilestone>()
                : await dbContext
                    .GoalMilestones.AsNoTracking()
                    .Include(m => m.Goal)
                        .ThenInclude(g => g.Shares)
                    .Where(m => milestoneIds.Contains(m.Id))
                    .ToDictionaryAsync(m => m.Id, cancellationToken);

        var routineMembersById = new Dictionary<Guid, List<Habit>>();
        if (routineStackIds.Count > 0)
        {
            var routineMembers = await dbContext
                .Habits.AsNoTracking()
                .Include(h => h.Shares)
                .Include(h => h.Goal)
                    .ThenInclude(g => g!.Shares)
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
            GoogleCalendarEventReminder reminder;
            string? requestedCalId = null;

            if (
                block.HabitId.HasValue && habitsById.TryGetValue(block.HabitId.Value, out var habit)
            )
            {
                var isHabitOwner = habit.UserId == userId;
                var isGoalOwner = habit.Goal?.UserId == userId;
                reminder = CalendarReminderResolver.ResolveForHabit(
                    isHabitOwner ? habit.CalendarReminderMode : null,
                    isHabitOwner ? habit.CalendarReminderMinutes : null,
                    isGoalOwner ? habit.Goal?.CalendarReminderMode : null,
                    isGoalOwner ? habit.Goal?.CalendarReminderMinutes : null
                );
                requestedCalId = ResolveEffectiveHabitTargetCalendarId(habit, userId);
            }
            else if (
                block.GoalMilestoneId.HasValue
                && milestonesById.TryGetValue(block.GoalMilestoneId.Value, out var milestone)
            )
            {
                var isGoalOwner = milestone.Goal.UserId == userId;
                reminder = CalendarReminderResolver.ResolveForGoal(
                    isGoalOwner
                        ? milestone.Goal.CalendarReminderMode
                        : CalendarReminderMode.Default,
                    isGoalOwner ? milestone.Goal.CalendarReminderMinutes : null
                );
                requestedCalId = ResolveGoalTargetCalendarId(milestone.Goal, userId);
            }
            else if (
                block.RoutineStackId.HasValue
                && routineMembersById.TryGetValue(block.RoutineStackId.Value, out var members)
                && members.Count > 0
            )
            {
                reminder = CalendarReminderResolver.ResolveForRoutineMembers(
                    members.Select(m =>
                    {
                        var isGoalOwner = m.Goal?.UserId == userId;
                        return (
                            m.CalendarReminderMode,
                            m.CalendarReminderMinutes,
                            isGoalOwner ? m.Goal?.CalendarReminderMode : null,
                            isGoalOwner ? m.Goal?.CalendarReminderMinutes : null
                        );
                    })
                );

                var distinctTargets = members
                    .Select(m =>
                    {
                        var eff = ResolveEffectiveHabitTargetCalendarId(m, userId);
                        return string.IsNullOrWhiteSpace(eff) ? defaultCalendarId : eff;
                    })
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                if (
                    distinctTargets.Count == 1
                    && !string.IsNullOrWhiteSpace(distinctTargets[0])
                    && !string.Equals(
                        distinctTargets[0],
                        defaultCalendarId,
                        StringComparison.Ordinal
                    )
                )
                {
                    requestedCalId = distinctTargets[0];
                }
            }
            else
            {
                reminder = GoogleCalendarEventReminder.CalendarDefault;
            }

            var targetCalendarId = conn is null
                ? defaultCalendarId
                : ValidateResolvedTargetCalendarId(
                    requestedCalId,
                    conn,
                    availableCalendars,
                    defaultCalendarId
                );

            result[block.Id] = new BlockGoogleSyncSpec(reminder, targetCalendarId);
        }

        return result;
    }

    private static string ValidateResolvedTargetCalendarId(
        string? requestedCalId,
        CalendarConnection conn,
        IReadOnlyList<GoogleCalendarListItemDto> availableCalendars,
        string defaultCalendarId
    )
    {
        if (string.IsNullOrWhiteSpace(requestedCalId))
        {
            return defaultCalendarId;
        }

        var trimmed = requestedCalId.Trim();
        if (
            string.Equals(trimmed, "primary", StringComparison.OrdinalIgnoreCase)
            || (
                !string.IsNullOrWhiteSpace(conn.AccountEmail)
                && string.Equals(
                    trimmed,
                    conn.AccountEmail.Trim(),
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
        {
            return defaultCalendarId;
        }

        var match = availableCalendars.FirstOrDefault(c =>
            string.Equals(c.Id, trimmed, StringComparison.Ordinal)
        );
        if (match is not null)
        {
            if (match.IsPrimary)
            {
                return defaultCalendarId;
            }

            if (
                !string.Equals(match.AccessRole, "owner", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(match.AccessRole, "writer", StringComparison.OrdinalIgnoreCase)
            )
            {
                return defaultCalendarId;
            }
        }

        return trimmed;
    }

    private static List<GoogleCalendarListItemDto> DeserializeAvailableCalendars(string json)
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
