namespace App.Core.Coach;

/// <summary>
/// Deterministic recurrence rules for Coach habits matching Slide's monthly/ordinal/interval
/// semantics while preserving Coach's Monday=1..Sunday=64 weekday bitmask.
/// </summary>
public static class HabitRecurrenceHelper
{
    private static readonly string[] MonthShortNames =
    [
        "",
        "Jan",
        "Feb",
        "Mar",
        "Apr",
        "May",
        "Jun",
        "Jul",
        "Aug",
        "Sep",
        "Oct",
        "Nov",
        "Dec",
    ];

    public static DateOnly ResolveDateInMonth(
        int year,
        int month,
        RecurrenceMonthlyPattern pattern,
        int? dayOfMonth,
        RecurrenceMonthlyOrdinal? ordinal,
        RecurrenceMonthlyDayType? dayType,
        int fallbackDay
    )
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);

        switch (pattern)
        {
            case RecurrenceMonthlyPattern.LastDayOfMonth:
                return new DateOnly(year, month, daysInMonth);

            case RecurrenceMonthlyPattern.OrdinalWeekday:
            {
                var safeOrdinal =
                    ordinal is { } o && Enum.IsDefined(o) ? o : RecurrenceMonthlyOrdinal.First;
                var safeDayType =
                    dayType is { } d && Enum.IsDefined(d) ? d : RecurrenceMonthlyDayType.Sunday;

                if (
                    safeDayType
                    is >= RecurrenceMonthlyDayType.Sunday
                        and <= RecurrenceMonthlyDayType.Saturday
                )
                {
                    var targetDow = (int)safeDayType;
                    if (safeOrdinal == RecurrenceMonthlyOrdinal.Last)
                    {
                        var lastDate = new DateOnly(year, month, daysInMonth);
                        var diff = ((int)lastDate.DayOfWeek - targetDow + 7) % 7;
                        return lastDate.AddDays(-diff);
                    }

                    var firstDow = (int)new DateOnly(year, month, 1).DayOfWeek;
                    var offset = (targetDow - firstDow + 7) % 7;
                    var day = 1 + offset + ((int)safeOrdinal - 1) * 7;
                    return new DateOnly(year, month, Math.Min(day, daysInMonth));
                }

                var isWeekdayTarget = safeDayType == RecurrenceMonthlyDayType.Weekday;
                if (safeOrdinal == RecurrenceMonthlyOrdinal.Last)
                {
                    for (var dayNum = daysInMonth; dayNum >= 1; dayNum--)
                    {
                        var candidate = new DateOnly(year, month, dayNum);
                        if (MatchesDayType(candidate.DayOfWeek, isWeekdayTarget))
                        {
                            return candidate;
                        }
                    }

                    return new DateOnly(year, month, daysInMonth);
                }

                var targetCount = (int)safeOrdinal;
                var count = 0;
                for (var dayNum = 1; dayNum <= daysInMonth; dayNum++)
                {
                    var candidate = new DateOnly(year, month, dayNum);
                    if (MatchesDayType(candidate.DayOfWeek, isWeekdayTarget))
                    {
                        count++;
                        if (count == targetCount)
                        {
                            return candidate;
                        }
                    }
                }

                return new DateOnly(year, month, daysInMonth);
            }

            default:
            {
                var desiredDay = dayOfMonth ?? fallbackDay;
                var clampedDay = Math.Min(Math.Clamp(desiredDay, 1, 31), daysInMonth);
                return new DateOnly(year, month, clampedDay);
            }
        }
    }

    public static bool IsScheduledOnDate(HabitScheduleSpec spec, DateOnly date)
    {
        if (date < spec.StartDate)
        {
            return false;
        }

        switch (spec.CadenceType)
        {
            case HabitCadenceType.Unscheduled:
                return false;

            case HabitCadenceType.Daily:
                return true;

            case HabitCadenceType.SpecificWeekdays:
                return CoachWeekdayMask.Contains(
                    spec.WeekdaysMask ?? CoachWeekdayMask.AllDays,
                    date.DayOfWeek
                );

            case HabitCadenceType.TimesPerWeek:
                return true;

            case HabitCadenceType.EveryNDays:
            {
                var interval = Math.Max(2, spec.EveryNDaysInterval ?? spec.RecurrenceInterval ?? 2);
                return (date.DayNumber - spec.StartDate.DayNumber) % interval == 0;
            }

            case HabitCadenceType.EveryNWeeks:
            {
                var intervalWeeks = Math.Max(1, spec.RecurrenceInterval ?? 2);
                var mask = (spec.WeekdaysMask ?? 0) & CoachWeekdayMask.AllDays;
                if (mask == 0)
                {
                    mask = CoachWeekdayMask.BitFor(spec.StartDate.DayOfWeek);
                }

                if (!CoachWeekdayMask.Contains(mask, date.DayOfWeek))
                {
                    return false;
                }

                var startWeekMonday = AdherenceCalculator.GetMondayOfWeek(spec.StartDate);
                var dateWeekMonday = AdherenceCalculator.GetMondayOfWeek(date);
                var weeksDiff = (dateWeekMonday.DayNumber - startWeekMonday.DayNumber) / 7;
                return weeksDiff >= 0 && weeksDiff % intervalWeeks == 0;
            }

            case HabitCadenceType.Monthly:
            {
                var intervalMonths = Math.Max(1, spec.RecurrenceInterval ?? 1);
                var monthsDiff =
                    (date.Year - spec.StartDate.Year) * 12 + (date.Month - spec.StartDate.Month);
                if (monthsDiff < 0 || monthsDiff % intervalMonths != 0)
                {
                    return false;
                }

                var target = ResolveDateInMonth(
                    date.Year,
                    date.Month,
                    spec.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth,
                    spec.RecurrenceDayOfMonth,
                    spec.RecurrenceMonthlyOrdinal,
                    spec.RecurrenceMonthlyDayType,
                    spec.StartDate.Day
                );
                return date == target;
            }

            case HabitCadenceType.Yearly:
            {
                var intervalYears = Math.Max(1, spec.RecurrenceInterval ?? 1);
                var targetMonth = Math.Clamp(
                    spec.RecurrenceMonthOfYear ?? spec.StartDate.Month,
                    1,
                    12
                );
                if (date.Month != targetMonth)
                {
                    return false;
                }

                var yearsDiff = date.Year - spec.StartDate.Year;
                if (yearsDiff < 0 || yearsDiff % intervalYears != 0)
                {
                    return false;
                }

                var target = ResolveDateInMonth(
                    date.Year,
                    targetMonth,
                    spec.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth,
                    spec.RecurrenceDayOfMonth,
                    spec.RecurrenceMonthlyOrdinal,
                    spec.RecurrenceMonthlyDayType,
                    spec.StartDate.Day
                );
                return date == target;
            }

            default:
                return true;
        }
    }

    public static DateOnly? GetNextScheduledDate(HabitScheduleSpec spec, DateOnly onOrAfterDate)
    {
        if (spec.CadenceType == HabitCadenceType.Unscheduled)
        {
            return null;
        }

        var cursor = onOrAfterDate < spec.StartDate ? spec.StartDate : onOrAfterDate;

        if (spec.CadenceType == HabitCadenceType.Monthly)
        {
            var intervalMonths = Math.Max(1, spec.RecurrenceInterval ?? 1);
            var monthsDiff =
                (cursor.Year - spec.StartDate.Year) * 12 + (cursor.Month - spec.StartDate.Month);
            var offset = monthsDiff % intervalMonths;
            var monthCursor = new DateOnly(cursor.Year, cursor.Month, 1);
            if (offset != 0)
            {
                monthCursor = monthCursor.AddMonths(intervalMonths - offset);
            }

            for (var i = 0; i < 120; i++)
            {
                var target = ResolveDateInMonth(
                    monthCursor.Year,
                    monthCursor.Month,
                    spec.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth,
                    spec.RecurrenceDayOfMonth,
                    spec.RecurrenceMonthlyOrdinal,
                    spec.RecurrenceMonthlyDayType,
                    spec.StartDate.Day
                );
                if (target >= cursor)
                {
                    return target;
                }

                monthCursor = monthCursor.AddMonths(intervalMonths);
            }

            return null;
        }

        if (spec.CadenceType == HabitCadenceType.Yearly)
        {
            var intervalYears = Math.Max(1, spec.RecurrenceInterval ?? 1);
            var targetMonth = Math.Clamp(spec.RecurrenceMonthOfYear ?? spec.StartDate.Month, 1, 12);
            var yearsDiff = cursor.Year - spec.StartDate.Year;
            var offset = yearsDiff % intervalYears;
            var year = offset == 0 ? cursor.Year : cursor.Year + (intervalYears - offset);

            for (var i = 0; i < 100; i++)
            {
                var target = ResolveDateInMonth(
                    year,
                    targetMonth,
                    spec.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth,
                    spec.RecurrenceDayOfMonth,
                    spec.RecurrenceMonthlyOrdinal,
                    spec.RecurrenceMonthlyDayType,
                    spec.StartDate.Day
                );
                if (target >= cursor)
                {
                    return target;
                }

                year += intervalYears;
            }

            return null;
        }

        for (var i = 0; i < 3660; i++)
        {
            var candidate = cursor.AddDays(i);
            if (IsScheduledOnDate(spec, candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static string FormatCadenceLabel(HabitScheduleSpec spec)
    {
        switch (spec.CadenceType)
        {
            case HabitCadenceType.Unscheduled:
                return "Unscheduled";

            case HabitCadenceType.Daily:
                return "Daily";

            case HabitCadenceType.SpecificWeekdays:
            {
                var mask = spec.WeekdaysMask ?? CoachWeekdayMask.AllDays;
                if (mask == CoachWeekdayMask.Weekdays)
                {
                    return "Every weekday (Mon - Fri)";
                }

                var days = FormatWeekdayMask(mask);
                return days.Length > 0 ? $"Weekly on {days}" : "Weekly";
            }

            case HabitCadenceType.TimesPerWeek:
                return $"{Math.Clamp(spec.TimesPerWeekTarget ?? 3, 1, 7)}x per week";

            case HabitCadenceType.EveryNDays:
            {
                var interval = Math.Max(2, spec.EveryNDaysInterval ?? spec.RecurrenceInterval ?? 2);
                return $"Every {interval} days";
            }

            case HabitCadenceType.EveryNWeeks:
            {
                var interval = Math.Max(1, spec.RecurrenceInterval ?? 2);
                var baseLabel = interval == 1 ? "Weekly" : $"Every {interval} weeks";
                var mask = (spec.WeekdaysMask ?? 0) & CoachWeekdayMask.AllDays;
                if (mask == 0)
                {
                    return baseLabel;
                }

                var days = FormatWeekdayMask(mask);
                return days.Length > 0 ? $"{baseLabel} on {days}" : baseLabel;
            }

            case HabitCadenceType.Monthly:
            {
                var interval = Math.Max(1, spec.RecurrenceInterval ?? 1);
                var baseLabel = interval == 1 ? "Monthly" : $"Every {interval} months";
                var pattern = spec.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth;

                if (pattern == RecurrenceMonthlyPattern.LastDayOfMonth)
                {
                    return $"{baseLabel} on the last day";
                }

                if (pattern == RecurrenceMonthlyPattern.OrdinalWeekday)
                {
                    var ord = FormatMonthlyOrdinal(
                        spec.RecurrenceMonthlyOrdinal ?? RecurrenceMonthlyOrdinal.First
                    );
                    var day = FormatMonthlyDayType(
                        spec.RecurrenceMonthlyDayType ?? RecurrenceMonthlyDayType.Monday
                    );
                    return $"{baseLabel} on the {ord} {day}";
                }

                var dom = Math.Clamp(spec.RecurrenceDayOfMonth ?? spec.StartDate.Day, 1, 31);
                return $"{baseLabel} on the {FormatOrdinalNumber(dom)}";
            }

            case HabitCadenceType.Yearly:
            {
                var interval = Math.Max(1, spec.RecurrenceInterval ?? 1);
                var baseLabel = interval == 1 ? "Yearly" : $"Every {interval} years";
                var month = Math.Clamp(spec.RecurrenceMonthOfYear ?? spec.StartDate.Month, 1, 12);
                var monthName = MonthShortNames[month];
                var pattern = spec.RecurrenceMonthlyPattern ?? RecurrenceMonthlyPattern.DayOfMonth;

                if (pattern == RecurrenceMonthlyPattern.LastDayOfMonth)
                {
                    return $"{baseLabel} on the last day of {monthName}";
                }

                if (pattern == RecurrenceMonthlyPattern.OrdinalWeekday)
                {
                    var ord = FormatMonthlyOrdinal(
                        spec.RecurrenceMonthlyOrdinal ?? RecurrenceMonthlyOrdinal.First
                    );
                    var day = FormatMonthlyDayType(
                        spec.RecurrenceMonthlyDayType ?? RecurrenceMonthlyDayType.Monday
                    );
                    return $"{baseLabel} on the {ord} {day} of {monthName}";
                }

                var dom = Math.Clamp(spec.RecurrenceDayOfMonth ?? spec.StartDate.Day, 1, 31);
                return $"{baseLabel} on {monthName} {dom}";
            }

            default:
                return "Daily";
        }
    }

    public static string FormatWeekdayMask(int mask)
    {
        var names = new List<string>(7);
        var ordered = new (int Bit, string Label)[]
        {
            (CoachWeekdayMask.Monday, "Mon"),
            (CoachWeekdayMask.Tuesday, "Tue"),
            (CoachWeekdayMask.Wednesday, "Wed"),
            (CoachWeekdayMask.Thursday, "Thu"),
            (CoachWeekdayMask.Friday, "Fri"),
            (CoachWeekdayMask.Saturday, "Sat"),
            (CoachWeekdayMask.Sunday, "Sun"),
        };

        foreach (var (bit, label) in ordered)
        {
            if ((mask & bit) != 0)
            {
                names.Add(label);
            }
        }

        return string.Join(", ", names);
    }

    public static string FormatOrdinalNumber(int number)
    {
        var mod100 = number % 100;
        if (mod100 is >= 11 and <= 13)
        {
            return $"{number}th";
        }

        var suffix = (number % 10) switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        };
        return $"{number}{suffix}";
    }

    private static string FormatMonthlyOrdinal(RecurrenceMonthlyOrdinal ordinal) =>
        ordinal switch
        {
            RecurrenceMonthlyOrdinal.First => "1st",
            RecurrenceMonthlyOrdinal.Second => "2nd",
            RecurrenceMonthlyOrdinal.Third => "3rd",
            RecurrenceMonthlyOrdinal.Fourth => "4th",
            RecurrenceMonthlyOrdinal.Last => "last",
            _ => "1st",
        };

    private static string FormatMonthlyDayType(RecurrenceMonthlyDayType dayType) =>
        dayType switch
        {
            RecurrenceMonthlyDayType.Sunday => "Sunday",
            RecurrenceMonthlyDayType.Monday => "Monday",
            RecurrenceMonthlyDayType.Tuesday => "Tuesday",
            RecurrenceMonthlyDayType.Wednesday => "Wednesday",
            RecurrenceMonthlyDayType.Thursday => "Thursday",
            RecurrenceMonthlyDayType.Friday => "Friday",
            RecurrenceMonthlyDayType.Saturday => "Saturday",
            RecurrenceMonthlyDayType.Weekday => "weekday",
            RecurrenceMonthlyDayType.WeekendDay => "weekend day",
            _ => "Sunday",
        };

    private static bool MatchesDayType(DayOfWeek dow, bool isWeekdayTarget)
    {
        var isWeekend = dow is DayOfWeek.Saturday or DayOfWeek.Sunday;
        return isWeekdayTarget ? !isWeekend : isWeekend;
    }
}
