namespace App.Core.Scheduling;

public static class CalendarReminderResolver
{
    public const int MinReminderMinutes = 0;
    public const int MaxReminderMinutes = 40320;

    public static GoogleCalendarEventReminder ResolveForGoal(
        CalendarReminderMode mode,
        int? minutes
    ) =>
        mode switch
        {
            CalendarReminderMode.Custom when minutes.HasValue => GoogleCalendarEventReminder.Popup(
                minutes.Value
            ),
            CalendarReminderMode.None => GoogleCalendarEventReminder.Disabled,
            _ => GoogleCalendarEventReminder.CalendarDefault,
        };

    public static GoogleCalendarEventReminder ResolveForHabit(
        CalendarReminderMode? habitMode,
        int? habitMinutes,
        CalendarReminderMode? goalMode = null,
        int? goalMinutes = null
    )
    {
        if (habitMode.HasValue)
        {
            return ResolveForGoal(habitMode.Value, habitMinutes);
        }

        if (goalMode.HasValue)
        {
            return ResolveForGoal(goalMode.Value, goalMinutes);
        }

        return GoogleCalendarEventReminder.CalendarDefault;
    }

    public static GoogleCalendarEventReminder ResolveForRoutineMembers(
        IEnumerable<(
            CalendarReminderMode? HabitMode,
            int? HabitMinutes,
            CalendarReminderMode? GoalMode,
            int? GoalMinutes
        )> members
    )
    {
        ArgumentNullException.ThrowIfNull(members);

        var any = false;
        var allDisabled = true;
        int? earliestPopupMinutes = null;

        foreach (var member in members)
        {
            any = true;
            var resolved = ResolveForHabit(
                member.HabitMode,
                member.HabitMinutes,
                member.GoalMode,
                member.GoalMinutes
            );

            if (!resolved.UseDefault && resolved.PopupMinutesBefore.HasValue)
            {
                allDisabled = false;
                earliestPopupMinutes = earliestPopupMinutes.HasValue
                    ? Math.Max(earliestPopupMinutes.Value, resolved.PopupMinutesBefore.Value)
                    : resolved.PopupMinutesBefore.Value;
            }
            else if (resolved.UseDefault)
            {
                allDisabled = false;
            }
        }

        if (!any)
        {
            return GoogleCalendarEventReminder.CalendarDefault;
        }

        if (earliestPopupMinutes.HasValue)
        {
            return GoogleCalendarEventReminder.Popup(earliestPopupMinutes.Value);
        }

        return allDisabled
            ? GoogleCalendarEventReminder.Disabled
            : GoogleCalendarEventReminder.CalendarDefault;
    }
}
