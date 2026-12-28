using App.Core.Coach;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class AdherenceCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    [TestMethod]
    public void IsScheduledOnDate_SupportsAllFourCadenceTypes()
    {
        var start = new DateOnly(2026, 6, 1);

        var daily = new HabitScheduleSpec(
            Guid.NewGuid(),
            HabitKind.Build,
            HabitCadenceType.Daily,
            null,
            null,
            null,
            start,
            null,
            null,
            false
        );
        Assert.IsTrue(AdherenceCalculator.IsScheduledOnDate(daily, start));
        Assert.IsFalse(AdherenceCalculator.IsScheduledOnDate(daily, start.AddDays(-1)));

        // Monday + Wednesday + Friday
        var mask = CoachWeekdayMask.Monday | CoachWeekdayMask.Wednesday | CoachWeekdayMask.Friday;
        var weekdays = daily with
        {
            CadenceType = HabitCadenceType.SpecificWeekdays,
            WeekdaysMask = mask,
        };
        // 2026-06-15 is Monday, 2026-06-16 is Tuesday
        Assert.IsTrue(AdherenceCalculator.IsScheduledOnDate(weekdays, new DateOnly(2026, 6, 15)));
        Assert.IsFalse(AdherenceCalculator.IsScheduledOnDate(weekdays, new DateOnly(2026, 6, 16)));
        Assert.IsTrue(AdherenceCalculator.IsScheduledOnDate(weekdays, new DateOnly(2026, 6, 17)));

        var every3 = daily with
        {
            CadenceType = HabitCadenceType.EveryNDays,
            EveryNDaysInterval = 3,
        };
        Assert.IsTrue(AdherenceCalculator.IsScheduledOnDate(every3, start));
        Assert.IsFalse(AdherenceCalculator.IsScheduledOnDate(every3, start.AddDays(1)));
        Assert.IsFalse(AdherenceCalculator.IsScheduledOnDate(every3, start.AddDays(2)));
        Assert.IsTrue(AdherenceCalculator.IsScheduledOnDate(every3, start.AddDays(3)));
    }

    [TestMethod]
    public void EvaluateHabit_FullAndMinimumViablePreserveStreak_PlannedSkipPausesStreak()
    {
        var start = Today.AddDays(-5);
        var spec = new HabitScheduleSpec(
            Guid.NewGuid(),
            HabitKind.Build,
            HabitCadenceType.Daily,
            null,
            null,
            null,
            start,
            null,
            null,
            false
        );

        var logs = new List<HabitLogPoint>
        {
            new(Today.AddDays(-5), HabitLogStatus.Full, null),
            new(Today.AddDays(-4), HabitLogStatus.MinimumViable, null),
            new(Today.AddDays(-3), HabitLogStatus.PlannedSkip, null),
            new(Today.AddDays(-2), HabitLogStatus.Full, null),
            new(Today.AddDays(-1), HabitLogStatus.MinimumViable, null),
        };

        var snap = AdherenceCalculator.EvaluateHabit(spec, logs, [], Today);

        Assert.AreEqual(4, snap.CurrentStreak);
        Assert.AreEqual(4, snap.BestStreak);
        Assert.AreEqual(100.0, snap.Rolling30DayConsistency);
        Assert.IsFalse(snap.IsNeverMissTwiceActive);
        Assert.IsGreaterThan(40.0, snap.HabitStrength);
    }

    [TestMethod]
    public void EvaluateHabit_MissYesterdayActivatesNeverMissTwice_UntilLoggedToday()
    {
        var start = Today.AddDays(-4);
        var spec = new HabitScheduleSpec(
            Guid.NewGuid(),
            HabitKind.Build,
            HabitCadenceType.Daily,
            null,
            null,
            null,
            start,
            null,
            null,
            false
        );

        var logs = new List<HabitLogPoint>
        {
            new(Today.AddDays(-4), HabitLogStatus.Full, null),
            new(Today.AddDays(-3), HabitLogStatus.Full, null),
            new(Today.AddDays(-2), HabitLogStatus.Full, null),
            // Yesterday (Today - 1) unlogged -> miss
        };

        var activeSnap = AdherenceCalculator.EvaluateHabit(spec, logs, [], Today);
        Assert.AreEqual(0, activeSnap.CurrentStreak);
        Assert.AreEqual(3, activeSnap.BestStreak);
        Assert.IsTrue(activeSnap.IsNeverMissTwiceActive);
        Assert.AreEqual(75.0, activeSnap.Rolling30DayConsistency);

        // Logging MinimumViable today clears Never Miss Twice and starts streak at 1
        logs.Add(new HabitLogPoint(Today, HabitLogStatus.MinimumViable, null));
        var recoveredSnap = AdherenceCalculator.EvaluateHabit(spec, logs, [], Today);
        Assert.AreEqual(1, recoveredSnap.CurrentStreak);
        Assert.IsFalse(recoveredSnap.IsNeverMissTwiceActive);
    }

    [TestMethod]
    public void EvaluateHabit_VacationPass_ExcludesDatesFromConsistencyDenominatorAndPreservesStreak()
    {
        var start = Today.AddDays(-4);
        var spec = new HabitScheduleSpec(
            Guid.NewGuid(),
            HabitKind.Build,
            HabitCadenceType.Daily,
            null,
            null,
            null,
            start,
            null,
            null,
            false
        );

        var logs = new List<HabitLogPoint>
        {
            new(Today.AddDays(-4), HabitLogStatus.Full, null),
            new(Today.AddDays(-3), HabitLogStatus.Full, null),
            new(Today, HabitLogStatus.Full, null),
        };
        var vacations = new List<VacationWindow> { new(Today.AddDays(-2), Today.AddDays(-1)) };

        var snap = AdherenceCalculator.EvaluateHabit(spec, logs, vacations, Today);
        Assert.AreEqual(3, snap.CurrentStreak);
        Assert.AreEqual(100.0, snap.Rolling30DayConsistency);
        Assert.IsFalse(snap.IsNeverMissTwiceActive);
    }

    [TestMethod]
    public void EvaluateQuitAvoidStatus_SupportsZeroToleranceAndDailyCapAndAutoClean()
    {
        Assert.AreEqual(
            HabitLogStatus.Full,
            AdherenceCalculator.EvaluateQuitAvoidStatus(0m, null, null)
        );
        Assert.AreEqual(
            HabitLogStatus.Slipped,
            AdherenceCalculator.EvaluateQuitAvoidStatus(1m, null, null)
        );
        Assert.AreEqual(
            HabitLogStatus.Full,
            AdherenceCalculator.EvaluateQuitAvoidStatus(2m, 2m, null)
        );
        Assert.AreEqual(
            HabitLogStatus.Slipped,
            AdherenceCalculator.EvaluateQuitAvoidStatus(3m, 2m, null)
        );

        // AutoCleanMode counts past unlogged days as clean automatically unless slipped
        var start = Today.AddDays(-3);
        var spec = new HabitScheduleSpec(
            Guid.NewGuid(),
            HabitKind.QuitAvoid,
            HabitCadenceType.Daily,
            null,
            null,
            null,
            start,
            null,
            null,
            AutoCleanMode: true
        );
        var snap = AdherenceCalculator.EvaluateHabit(spec, [], [], Today);
        Assert.AreEqual(3, snap.CurrentStreak);
        Assert.AreEqual(100.0, snap.Rolling30DayConsistency);
    }

    [TestMethod]
    public void EvaluateRampSuggestion_ProposesStepUpAfterHighAdherence_AndStepDownOnSlump()
    {
        var start = Today.AddDays(-14);
        var spec = new HabitScheduleSpec(
            Guid.NewGuid(),
            HabitKind.Quantitative,
            HabitCadenceType.Daily,
            null,
            null,
            null,
            start,
            TargetValue: 20m,
            null,
            false
        );

        var consistentLogs = Enumerable
            .Range(1, 14)
            .Select(i => new HabitLogPoint(Today.AddDays(-i), HabitLogStatus.Full, 20m))
            .ToList();

        var stepUp = AdherenceCalculator.EvaluateRampSuggestion(
            spec,
            consistentLogs,
            [],
            Today,
            stepDelta: 5m,
            intervalWeeks: 2,
            maxTarget: 30m,
            lastRampEvaluatedDate: null
        );

        Assert.IsTrue(stepUp.ShouldPropose);
        Assert.IsTrue(stepUp.IsStepUp);
        Assert.AreEqual(25m, stepUp.ProposedTarget);

        // Now simulate a slump across the last 7 days
        var slumpLogs = Enumerable
            .Range(8, 7)
            .Select(i => new HabitLogPoint(Today.AddDays(-i), HabitLogStatus.Full, 20m))
            .Concat([new HabitLogPoint(Today.AddDays(-2), HabitLogStatus.Slipped, 0m)])
            .ToList();

        var stepDown = AdherenceCalculator.EvaluateRampSuggestion(
            spec,
            slumpLogs,
            [],
            Today,
            stepDelta: 5m,
            intervalWeeks: 2,
            maxTarget: 30m,
            lastRampEvaluatedDate: null
        );

        Assert.IsTrue(stepDown.ShouldPropose);
        Assert.IsFalse(stepDown.IsStepUp);
        Assert.AreEqual(15m, stepDown.ProposedTarget);
    }

    [TestMethod]
    public void EvaluateHabit_QuantitativeInProgressOnTodayRemainsUnpenalized_AndMissedOncePast()
    {
        var start = Today.AddDays(-2);
        var spec = new HabitScheduleSpec(
            Guid.NewGuid(),
            HabitKind.Quantitative,
            HabitCadenceType.Daily,
            null,
            null,
            null,
            start,
            TargetValue: 64m,
            null,
            false
        );

        var logs = new List<HabitLogPoint>
        {
            new(Today.AddDays(-2), HabitLogStatus.Full, 64m),
            new(Today, HabitLogStatus.InProgress, 16m),
        };

        var snapWithTodayInProgress = AdherenceCalculator.EvaluateHabit(spec, logs, [], Today);
        // Day -2 is Full, Day -1 is unlogged Missed, Today is InProgress (unpenalized remaining today -> 1/2 past days)
        Assert.AreEqual(50.0, snapWithTodayInProgress.Rolling30DayConsistency);
        Assert.AreEqual(0, snapWithTodayInProgress.CurrentStreak);

        // Once tomorrow arrives, yesterday's partial InProgress without reaching target counts as Missed
        var pastOnlyLogs = new List<HabitLogPoint>
        {
            new(Today.AddDays(-2), HabitLogStatus.Full, 64m),
            new(Today.AddDays(-1), HabitLogStatus.InProgress, 16m),
        };
        var snapNextDay = AdherenceCalculator.EvaluateHabit(spec, pastOnlyLogs, [], Today);
        Assert.AreEqual(50.0, snapNextDay.Rolling30DayConsistency);
        Assert.IsTrue(snapNextDay.IsNeverMissTwiceActive);
    }
}
