using App.Core.Coach;
using App.Core.Scheduling;

namespace App.Data.Entities;

public sealed class Goal : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public Guid? LifeAreaId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? WhyStatement { get; set; }

    public GoalStatus Status { get; set; } = GoalStatus.Active;

    public DateOnly? TargetDate { get; set; }

    public decimal? TargetValue { get; set; }

    public string? TargetUnit { get; set; }

    public decimal? CurrentValue { get; set; }

    public int SortOrder { get; set; }

    public GoalCalendarScopeMode CalendarConflictMode { get; set; } = GoalCalendarScopeMode.Default;

    public string? ConflictCalendarIdsJson { get; set; }

    public CalendarReminderMode CalendarReminderMode { get; set; } = CalendarReminderMode.Default;

    public int? CalendarReminderMinutes { get; set; }

    public string? TargetCalendarId { get; set; }

    public string? TargetCalendarName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public LifeArea? LifeArea { get; set; }

    public ICollection<GoalMilestone> Milestones { get; set; } = new List<GoalMilestone>();

    public ICollection<Habit> Habits { get; set; } = new List<Habit>();

    public ICollection<GoalShare> Shares { get; set; } = new List<GoalShare>();
}
