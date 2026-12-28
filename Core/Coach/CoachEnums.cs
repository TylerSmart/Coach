using System.Text.Json.Serialization;

namespace App.Core.Coach;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CoachPersonaPreset
{
    SupportivePragmatic = 0,
    DirectToughLove = 1,
    AnalyticalDataDriven = 2,
    WarmAccountability = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EnergyPeakWindow
{
    Morning = 0,
    Midday = 1,
    Afternoon = 2,
    Evening = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GoalStatus
{
    Active = 0,
    Paused = 1,
    Completed = 2,
    Archived = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HabitKind
{
    Build = 0,
    QuitAvoid = 1,
    Quantitative = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HabitCadenceType
{
    Daily = 0,
    SpecificWeekdays = 1,
    TimesPerWeek = 2,
    EveryNDays = 3,
    Unscheduled = 4,
    EveryNWeeks = 5,
    Monthly = 6,
    Yearly = 7,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecurrenceMonthlyPattern
{
    DayOfMonth = 0,
    OrdinalWeekday = 1,
    LastDayOfMonth = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecurrenceMonthlyOrdinal
{
    First = 1,
    Second = 2,
    Third = 3,
    Fourth = 4,
    Last = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecurrenceMonthlyDayType
{
    Sunday = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 3,
    Thursday = 4,
    Friday = 5,
    Saturday = 6,
    Weekday = 7,
    WeekendDay = 8,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HabitLogStatus
{
    Full = 0,
    MinimumViable = 1,
    PlannedSkip = 2,
    Slipped = 3,
    Missed = 4,
    InProgress = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ShareRole
{
    Viewer = 0,
    Collaborator = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ShareStatus
{
    Pending = 0,
    Accepted = 1,
    Declined = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ShareAccessRole
{
    Owner = 0,
    Collaborator = 1,
    Viewer = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HabitSharingMode
{
    Independent = 0,
    SharedCompletion = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SharedItemType
{
    Goal = 0,
    Habit = 1,
}

public static class CoachSlipReasonTags
{
    public const string TooTired = "TooTired";
    public const string CalendarConflict = "CalendarConflict";
    public const string Forgot = "Forgot";
    public const string LowMotivation = "LowMotivation";
    public const string Travel = "Travel";
    public const string Sick = "Sick";
    public const string Overcommitted = "Overcommitted";

    public static readonly IReadOnlyList<string> BuiltIn =
    [
        TooTired,
        CalendarConflict,
        Forgot,
        LowMotivation,
        Travel,
        Sick,
        Overcommitted,
    ];
}

public static class CoachWeekdayMask
{
    public const int Monday = 1 << 0;
    public const int Tuesday = 1 << 1;
    public const int Wednesday = 1 << 2;
    public const int Thursday = 1 << 3;
    public const int Friday = 1 << 4;
    public const int Saturday = 1 << 5;
    public const int Sunday = 1 << 6;
    public const int AllDays = Monday | Tuesday | Wednesday | Thursday | Friday | Saturday | Sunday;
    public const int Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday;

    public static int BitFor(DayOfWeek dayOfWeek) =>
        dayOfWeek switch
        {
            DayOfWeek.Monday => Monday,
            DayOfWeek.Tuesday => Tuesday,
            DayOfWeek.Wednesday => Wednesday,
            DayOfWeek.Thursday => Thursday,
            DayOfWeek.Friday => Friday,
            DayOfWeek.Saturday => Saturday,
            DayOfWeek.Sunday => Sunday,
            _ => Monday,
        };

    public static bool Contains(int mask, DayOfWeek dayOfWeek) => (mask & BitFor(dayOfWeek)) != 0;
}
