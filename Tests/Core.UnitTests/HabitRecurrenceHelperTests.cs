using App.Core.Coach;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class HabitRecurrenceHelperTests
{
    private static HabitScheduleSpec BaseSpec(
        HabitCadenceType cadence,
        DateOnly startDate,
        int? weekdaysMask = null,
        int? timesPerWeek = null,
        int? everyNDays = null,
        int? recurrenceInterval = null,
        int? dayOfMonth = null,
        int? monthOfYear = null,
        RecurrenceMonthlyPattern? monthlyPattern = null,
        RecurrenceMonthlyOrdinal? monthlyOrdinal = null,
        RecurrenceMonthlyDayType? monthlyDayType = null
    ) =>
        new(
            Guid.NewGuid(),
            HabitKind.Build,
            cadence,
            weekdaysMask,
            timesPerWeek,
            everyNDays,
            startDate,
            null,
            null,
            false,
            recurrenceInterval,
            dayOfMonth,
            monthOfYear,
            monthlyPattern,
            monthlyOrdinal,
            monthlyDayType
        );

    [TestMethod]
    public void Unscheduled_IsNeverScheduled_NeverBreaksStreak_AndTracksCompletions()
    {
        var start = new DateOnly(2026, 6, 1);
        var today = new DateOnly(2026, 6, 15);
        var spec = BaseSpec(HabitCadenceType.Unscheduled, start);

        Assert.IsFalse(HabitRecurrenceHelper.IsScheduledOnDate(spec, start));
        Assert.IsFalse(HabitRecurrenceHelper.IsScheduledOnDate(spec, today));
        Assert.IsNull(HabitRecurrenceHelper.GetNextScheduledDate(spec, today));
        Assert.AreEqual("Unscheduled", HabitRecurrenceHelper.FormatCadenceLabel(spec));

        var logs = new List<HabitLogPoint>
        {
            new(new DateOnly(2026, 6, 10), HabitLogStatus.Full, null),
            new(today, HabitLogStatus.Full, null),
        };
        var snap = AdherenceCalculator.EvaluateHabit(spec, logs, [], today);

        Assert.IsFalse(snap.IsScheduledToday);
        Assert.IsFalse(snap.IsNeverMissTwiceActive);
        Assert.AreEqual(0, snap.WeeklyTargetCount);
        Assert.AreEqual(1, snap.WeeklyCompletedCount); // 2026-06-15 is Monday
        Assert.AreEqual(2, snap.TotalFullCount);
        Assert.AreEqual(0.0, snap.Rolling30DayConsistency);
        Assert.AreEqual(0.0, snap.HabitStrength);
        Assert.AreEqual(0, snap.CurrentStreak);
        Assert.AreEqual(today, snap.LastCompletedDate);

        var ramp = AdherenceCalculator.EvaluateRampSuggestion(
            spec with
            {
                TargetValue = 10m,
            },
            logs,
            [],
            today,
            stepDelta: 2m,
            intervalWeeks: 1,
            maxTarget: 20m,
            lastRampEvaluatedDate: null
        );
        Assert.IsFalse(ramp.ShouldPropose);
    }

    [TestMethod]
    public void EveryNWeeks_MatchesBiweeklyAndTriweeklyWithMondayWeekAlignment()
    {
        // 2026-06-02 is Tuesday
        var start = new DateOnly(2026, 6, 2);

        // Biweekly with no mask defaults to start weekday (Tuesday)
        var biweeklyDefault = BaseSpec(HabitCadenceType.EveryNWeeks, start, recurrenceInterval: 2);
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyDefault, new DateOnly(2026, 6, 2))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyDefault, new DateOnly(2026, 6, 9))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyDefault, new DateOnly(2026, 6, 16))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyDefault, new DateOnly(2026, 6, 18))
        );
        Assert.AreEqual("Every 2 weeks", HabitRecurrenceHelper.FormatCadenceLabel(biweeklyDefault));

        // Biweekly on Tue & Thu (CoachWeekdayMask: Tue = 1<<1, Thu = 1<<3)
        var tueThuMask = CoachWeekdayMask.Tuesday | CoachWeekdayMask.Thursday;
        var biweeklyMask = BaseSpec(
            HabitCadenceType.EveryNWeeks,
            start,
            weekdaysMask: tueThuMask,
            recurrenceInterval: 2
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyMask, new DateOnly(2026, 6, 2))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyMask, new DateOnly(2026, 6, 4))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyMask, new DateOnly(2026, 6, 9))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyMask, new DateOnly(2026, 6, 16))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(biweeklyMask, new DateOnly(2026, 6, 18))
        );
        Assert.AreEqual(
            "Every 2 weeks on Tue, Thu",
            HabitRecurrenceHelper.FormatCadenceLabel(biweeklyMask)
        );

        // Every 3 weeks
        var triweekly = BaseSpec(HabitCadenceType.EveryNWeeks, start, recurrenceInterval: 3);
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(triweekly, new DateOnly(2026, 6, 23))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(triweekly, new DateOnly(2026, 6, 16))
        );
        Assert.AreEqual(
            new DateOnly(2026, 6, 23),
            HabitRecurrenceHelper.GetNextScheduledDate(triweekly, new DateOnly(2026, 6, 10))
        );
    }

    [TestMethod]
    public void Monthly_DayOfMonth_Clamping_OrdinalWeekday_AndLastDay()
    {
        var start = new DateOnly(2026, 1, 1);

        // 21st of every month
        var monthly21 = BaseSpec(
            HabitCadenceType.Monthly,
            start,
            recurrenceInterval: 1,
            dayOfMonth: 21,
            monthlyPattern: RecurrenceMonthlyPattern.DayOfMonth
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(monthly21, new DateOnly(2026, 1, 21))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(monthly21, new DateOnly(2026, 2, 21))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(monthly21, new DateOnly(2026, 2, 22))
        );
        Assert.AreEqual("Monthly on the 21st", HabitRecurrenceHelper.FormatCadenceLabel(monthly21));

        // Day 31 clamps to Feb 28 (2027 non-leap) and Feb 29 (2028 leap), snaps back to Mar 31
        var monthly31 = BaseSpec(
            HabitCadenceType.Monthly,
            new DateOnly(2027, 1, 31),
            recurrenceInterval: 1,
            dayOfMonth: 31,
            monthlyPattern: RecurrenceMonthlyPattern.DayOfMonth
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(monthly31, new DateOnly(2027, 2, 28))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(monthly31, new DateOnly(2027, 3, 31))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(monthly31, new DateOnly(2028, 2, 29))
        );

        // 2nd Friday of every month (Feb 2026: Feb 6 = 1st Fri, Feb 13 = 2nd Fri)
        var secondFriday = BaseSpec(
            HabitCadenceType.Monthly,
            start,
            recurrenceInterval: 1,
            monthlyPattern: RecurrenceMonthlyPattern.OrdinalWeekday,
            monthlyOrdinal: RecurrenceMonthlyOrdinal.Second,
            monthlyDayType: RecurrenceMonthlyDayType.Friday
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(secondFriday, new DateOnly(2026, 1, 9))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(secondFriday, new DateOnly(2026, 2, 13))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(secondFriday, new DateOnly(2026, 2, 6))
        );
        Assert.AreEqual(
            "Monthly on the 2nd Friday",
            HabitRecurrenceHelper.FormatCadenceLabel(secondFriday)
        );

        // Every 3 months on the 1st weekday (Jan 1 Thu, Apr 1 Wed, Jul 1 Wed)
        var quarterlyWeekday = BaseSpec(
            HabitCadenceType.Monthly,
            start,
            recurrenceInterval: 3,
            monthlyPattern: RecurrenceMonthlyPattern.OrdinalWeekday,
            monthlyOrdinal: RecurrenceMonthlyOrdinal.First,
            monthlyDayType: RecurrenceMonthlyDayType.Weekday
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(quarterlyWeekday, new DateOnly(2026, 1, 1))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(quarterlyWeekday, new DateOnly(2026, 2, 2))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(quarterlyWeekday, new DateOnly(2026, 4, 1))
        );
        Assert.AreEqual(
            "Every 3 months on the 1st weekday",
            HabitRecurrenceHelper.FormatCadenceLabel(quarterlyWeekday)
        );

        // Last weekend day of month (Jan 2026 ends on Saturday Jan 31; Feb 2026 ends on Saturday Feb 28)
        var lastWeekend = BaseSpec(
            HabitCadenceType.Monthly,
            start,
            recurrenceInterval: 1,
            monthlyPattern: RecurrenceMonthlyPattern.OrdinalWeekday,
            monthlyOrdinal: RecurrenceMonthlyOrdinal.Last,
            monthlyDayType: RecurrenceMonthlyDayType.WeekendDay
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(lastWeekend, new DateOnly(2026, 1, 31))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(lastWeekend, new DateOnly(2026, 2, 28))
        );

        // Last day of month
        var lastDay = BaseSpec(
            HabitCadenceType.Monthly,
            start,
            recurrenceInterval: 1,
            monthlyPattern: RecurrenceMonthlyPattern.LastDayOfMonth
        );
        Assert.IsTrue(HabitRecurrenceHelper.IsScheduledOnDate(lastDay, new DateOnly(2026, 2, 28)));
        Assert.IsTrue(HabitRecurrenceHelper.IsScheduledOnDate(lastDay, new DateOnly(2026, 4, 30)));
        Assert.IsFalse(HabitRecurrenceHelper.IsScheduledOnDate(lastDay, new DateOnly(2026, 4, 29)));
        Assert.AreEqual(
            "Monthly on the last day",
            HabitRecurrenceHelper.FormatCadenceLabel(lastDay)
        );
    }

    [TestMethod]
    public void Yearly_LeapYear_OrdinalWeekday_AndLastDay()
    {
        // Leap day Feb 29 clamps to Feb 28 in non-leap years
        var feb29 = BaseSpec(
            HabitCadenceType.Yearly,
            new DateOnly(2024, 2, 29),
            recurrenceInterval: 1,
            dayOfMonth: 29,
            monthOfYear: 2,
            monthlyPattern: RecurrenceMonthlyPattern.DayOfMonth
        );
        Assert.IsTrue(HabitRecurrenceHelper.IsScheduledOnDate(feb29, new DateOnly(2024, 2, 29)));
        Assert.IsTrue(HabitRecurrenceHelper.IsScheduledOnDate(feb29, new DateOnly(2025, 2, 28)));
        Assert.IsTrue(HabitRecurrenceHelper.IsScheduledOnDate(feb29, new DateOnly(2028, 2, 29)));
        Assert.AreEqual("Yearly on Feb 29", HabitRecurrenceHelper.FormatCadenceLabel(feb29));

        // 4th Thursday of November (2026: Nov 26)
        var thanksgiving = BaseSpec(
            HabitCadenceType.Yearly,
            new DateOnly(2026, 1, 1),
            recurrenceInterval: 1,
            monthOfYear: 11,
            monthlyPattern: RecurrenceMonthlyPattern.OrdinalWeekday,
            monthlyOrdinal: RecurrenceMonthlyOrdinal.Fourth,
            monthlyDayType: RecurrenceMonthlyDayType.Thursday
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(thanksgiving, new DateOnly(2026, 11, 26))
        );
        Assert.AreEqual(
            new DateOnly(2026, 11, 26),
            HabitRecurrenceHelper.GetNextScheduledDate(thanksgiving, new DateOnly(2026, 1, 5))
        );
        Assert.AreEqual(
            "Yearly on the 4th Thursday of Nov",
            HabitRecurrenceHelper.FormatCadenceLabel(thanksgiving)
        );

        // Last day of December
        var yearEnd = BaseSpec(
            HabitCadenceType.Yearly,
            new DateOnly(2026, 1, 1),
            recurrenceInterval: 1,
            monthOfYear: 12,
            monthlyPattern: RecurrenceMonthlyPattern.LastDayOfMonth
        );
        Assert.IsTrue(HabitRecurrenceHelper.IsScheduledOnDate(yearEnd, new DateOnly(2026, 12, 31)));
        Assert.AreEqual(
            "Yearly on the last day of Dec",
            HabitRecurrenceHelper.FormatCadenceLabel(yearEnd)
        );
    }

    [TestMethod]
    public void SpecificWeekdays_EveryWeekdayAndSingleWeekday_AndFourthVsLastSunday()
    {
        var start = new DateOnly(2026, 12, 21); // Monday

        // Every weekday (Mon - Fri = 31)
        var weekdays = BaseSpec(
            HabitCadenceType.SpecificWeekdays,
            start,
            weekdaysMask: CoachWeekdayMask.Weekdays
        );
        Assert.AreEqual(
            "Every weekday (Mon - Fri)",
            HabitRecurrenceHelper.FormatCadenceLabel(weekdays)
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(weekdays, new DateOnly(2026, 12, 25))
        ); // Fri
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(weekdays, new DateOnly(2026, 12, 26))
        ); // Sat
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(weekdays, new DateOnly(2026, 12, 27))
        ); // Sun
        Assert.AreEqual(
            new DateOnly(2026, 12, 28),
            HabitRecurrenceHelper.GetNextScheduledDate(weekdays, new DateOnly(2026, 12, 26))
        );

        // Single weekday (Tue)
        var tuesdayOnly = BaseSpec(
            HabitCadenceType.SpecificWeekdays,
            start,
            weekdaysMask: CoachWeekdayMask.Tuesday
        );
        Assert.AreEqual("Weekly on Tue", HabitRecurrenceHelper.FormatCadenceLabel(tuesdayOnly));
        Assert.AreEqual(
            new DateOnly(2026, 12, 22),
            HabitRecurrenceHelper.GetNextScheduledDate(tuesdayOnly, start)
        );

        // 4th Sunday vs Last Sunday in Jan 2027 (Sundays: 3, 10, 17, 24, 31)
        var fourthSunday = BaseSpec(
            HabitCadenceType.Monthly,
            new DateOnly(2027, 1, 1),
            recurrenceInterval: 1,
            monthlyPattern: RecurrenceMonthlyPattern.OrdinalWeekday,
            monthlyOrdinal: RecurrenceMonthlyOrdinal.Fourth,
            monthlyDayType: RecurrenceMonthlyDayType.Sunday
        );
        var lastSunday = BaseSpec(
            HabitCadenceType.Monthly,
            new DateOnly(2027, 1, 1),
            recurrenceInterval: 1,
            monthlyPattern: RecurrenceMonthlyPattern.OrdinalWeekday,
            monthlyOrdinal: RecurrenceMonthlyOrdinal.Last,
            monthlyDayType: RecurrenceMonthlyDayType.Sunday
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(fourthSunday, new DateOnly(2027, 1, 24))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(fourthSunday, new DateOnly(2027, 1, 31))
        );
        Assert.IsTrue(
            HabitRecurrenceHelper.IsScheduledOnDate(lastSunday, new DateOnly(2027, 1, 31))
        );
        Assert.IsFalse(
            HabitRecurrenceHelper.IsScheduledOnDate(lastSunday, new DateOnly(2027, 1, 24))
        );
    }
}
