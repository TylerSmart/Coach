using App.Core.Scheduling;

namespace App.Data.Entities;

public sealed class ScheduledBlock : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public Guid? HabitId { get; set; }

    public Guid? RoutineStackId { get; set; }

    public Guid? GoalMilestoneId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public DateOnly LocalDate { get; set; }

    public DateTimeOffset StartUtc { get; set; }

    public DateTimeOffset EndUtc { get; set; }

    public int BufferMinutes { get; set; } = 5;

    public ScheduledBlockStatus Status { get; set; } = ScheduledBlockStatus.Proposed;

    public bool HasConflict { get; set; }

    public string? ConflictReason { get; set; }

    public string? IgnoredConflictEventKeysJson { get; set; }

    public string? ExternalGoogleEventId { get; set; }

    public string? ExternalGoogleCalendarId { get; set; }

    public bool IsMinimumViable { get; set; }

    public string? AiRationale { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public Habit? Habit { get; set; }

    public RoutineStack? RoutineStack { get; set; }

    public GoalMilestone? GoalMilestone { get; set; }
}
