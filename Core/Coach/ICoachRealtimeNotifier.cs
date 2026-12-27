namespace App.Core.Coach;

public interface ICoachRealtimeNotifier
{
    Task NotifyUserAsync(
        Guid userId,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default
    );

    Task NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default
    );
}

public static class CoachRealtimeEvents
{
    public const string HabitLogged = "habit.logged";
    public const string HabitChanged = "habit.changed";
    public const string GoalChanged = "goal.changed";
    public const string RoutineChanged = "routine.changed";
    public const string CheckInUpdated = "checkin.updated";
    public const string ScheduleUpdated = "schedule.updated";
    public const string ConflictDetected = "schedule.conflict";
    public const string AiJobUpdated = "ai.job.updated";
    public const string BriefReady = "ai.brief.ready";
    public const string ProposalUpdated = "ai.proposal.updated";
    public const string ShareInviteUpdated = "share.invite.updated";
}

public sealed class NoOpCoachRealtimeNotifier : ICoachRealtimeNotifier
{
    public Task NotifyUserAsync(
        Guid userId,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default
    ) => Task.CompletedTask;

    public Task NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default
    ) => Task.CompletedTask;
}
