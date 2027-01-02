using App.Core.Coach;
using App.Core.Scheduling;

namespace App.Data.Entities;

public sealed class Habit : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public Guid? GoalId { get; set; }

    public Guid? LifeAreaId { get; set; }

    public Guid? RoutineStackId { get; set; }

    public int? RoutineOrder { get; set; }

    public Guid? StackedAfterHabitId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public HabitKind Kind { get; set; } = HabitKind.Build;

    public HabitCadenceType CadenceType { get; set; } = HabitCadenceType.Daily;

    public int? WeekdaysMask { get; set; } = CoachWeekdayMask.AllDays;

    public int? TimesPerWeekTarget { get; set; }

    public int? EveryNDaysInterval { get; set; }

    public int? RecurrenceInterval { get; set; }

    public int? RecurrenceDayOfMonth { get; set; }

    public int? RecurrenceMonthOfYear { get; set; }

    public RecurrenceMonthlyPattern? RecurrenceMonthlyPattern { get; set; }

    public RecurrenceMonthlyOrdinal? RecurrenceMonthlyOrdinal { get; set; }

    public RecurrenceMonthlyDayType? RecurrenceMonthlyDayType { get; set; }

    public DateOnly StartDate { get; set; }

    public decimal? TargetValue { get; set; }

    public string? TargetUnit { get; set; }

    public string? MinimumViableTitle { get; set; }

    public decimal? MinimumViableTarget { get; set; }

    public decimal? MaxAllowedValue { get; set; }

    public bool AutoCleanMode { get; set; }

    public string? CueText { get; set; }

    public string? IfThenPlan { get; set; }

    public string? WhyStatement { get; set; }

    public string? PreferredWindowStartLocal { get; set; }

    public string? PreferredWindowEndLocal { get; set; }

    public string? PreferredWindowsJson { get; set; }

    public int? EstimatedMinutes { get; set; }

    public int BufferMinutes { get; set; } = 5;

    public GoalCalendarScopeMode? CalendarConflictMode { get; set; }

    public string? ConflictCalendarIdsJson { get; set; }

    public CalendarReminderMode? CalendarReminderMode { get; set; }

    public int? CalendarReminderMinutes { get; set; }

    public string? TargetCalendarId { get; set; }

    public string? TargetCalendarName { get; set; }

    public bool AutoScheduleEnabled { get; set; }

    public bool RampEnabled { get; set; }

    public decimal? RampStepDelta { get; set; }

    public int? RampIntervalWeeks { get; set; }

    public decimal? RampMaxTarget { get; set; }

    public DateOnly? LastRampEvaluatedDate { get; set; }

    public bool IsMutedForPush { get; set; }

    public bool IsArchived { get; set; }

    public HabitSharingMode SharingMode { get; set; } = HabitSharingMode.Independent;

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public Goal? Goal { get; set; }

    public LifeArea? LifeArea { get; set; }

    public RoutineStack? RoutineStack { get; set; }

    public Habit? StackedAfterHabit { get; set; }

    public ICollection<HabitLog> Logs { get; set; } = new List<HabitLog>();

    public ICollection<HabitShare> Shares { get; set; } = new List<HabitShare>();
}
