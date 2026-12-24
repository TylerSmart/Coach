using System.Text.Json.Serialization;

namespace App.Core.Scheduling;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CalendarProvider
{
    Google = 0,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExternalEventBusyState
{
    Busy = 0,
    Free = 1,
    Tentative = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScheduledBlockStatus
{
    Proposed = 0,
    Confirmed = 1,
    Synced = 2,
    Completed = 3,
    Skipped = 4,
    ConflictDetected = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConflictResolutionAction
{
    MoveToNextOpenSlot = 0,
    SwitchToMinimumViable = 1,
    MarkPlannedSkip = 2,
    IgnoreConflict = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GoalCalendarScopeMode
{
    Default = 0,
    DefaultPlusAdditional = 1,
    CustomOnly = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CalendarReminderMode
{
    Default = 0,
    Custom = 1,
    None = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RescheduleBlockScope
{
    Auto = 0,
    LaterToday = 1,
    LaterThisWeek = 2,
}
