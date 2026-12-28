namespace App.Core.Coach;

public sealed record HabitScheduleSpec(
    Guid HabitId,
    HabitKind Kind,
    HabitCadenceType CadenceType,
    int? WeekdaysMask,
    int? TimesPerWeekTarget,
    int? EveryNDaysInterval,
    DateOnly StartDate,
    decimal? TargetValue,
    decimal? MaxAllowedValue,
    bool AutoCleanMode,
    int? RecurrenceInterval = null,
    int? RecurrenceDayOfMonth = null,
    int? RecurrenceMonthOfYear = null,
    RecurrenceMonthlyPattern? RecurrenceMonthlyPattern = null,
    RecurrenceMonthlyOrdinal? RecurrenceMonthlyOrdinal = null,
    RecurrenceMonthlyDayType? RecurrenceMonthlyDayType = null
);

public sealed record HabitLogPoint(DateOnly LocalDate, HabitLogStatus Status, decimal? LoggedValue);

public sealed record VacationWindow(DateOnly StartDate, DateOnly EndDate);

public sealed record RampEvaluationResult(
    bool ShouldPropose,
    bool IsStepUp,
    decimal CurrentTarget,
    decimal ProposedTarget,
    double AdherencePercent,
    string Rationale
);

/// <summary>
/// Pure deterministic adherence and anti-breaking behavioral engine.
/// </summary>
public static class AdherenceCalculator
{
    private const double StrengthAlpha = 0.15;

    public static DateOnly GetMondayOfWeek(DateOnly date)
    {
        var diff = ((int)date.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        return date.AddDays(-diff);
    }

    public static bool IsOnVacation(DateOnly date, IReadOnlyList<VacationWindow> vacations)
    {
        for (var i = 0; i < vacations.Count; i++)
        {
            if (date >= vacations[i].StartDate && date <= vacations[i].EndDate)
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsScheduledOnDate(HabitScheduleSpec spec, DateOnly date) =>
        HabitRecurrenceHelper.IsScheduledOnDate(spec, date);

    public static HabitLogStatus EvaluateQuitAvoidStatus(
        decimal? loggedValue,
        decimal? maxAllowedValue,
        HabitLogStatus? explicitStatus
    )
    {
        if (
            explicitStatus
            is HabitLogStatus.PlannedSkip
                or HabitLogStatus.Slipped
                or HabitLogStatus.Missed
                or HabitLogStatus.MinimumViable
        )
        {
            return explicitStatus.Value;
        }

        if (maxAllowedValue.HasValue && loggedValue.HasValue)
        {
            return loggedValue.Value <= maxAllowedValue.Value
                ? HabitLogStatus.Full
                : HabitLogStatus.Slipped;
        }

        if (!maxAllowedValue.HasValue && loggedValue.HasValue && loggedValue.Value > 0m)
        {
            return HabitLogStatus.Slipped;
        }

        return explicitStatus ?? HabitLogStatus.Full;
    }

    public static HabitAdherenceSnapshotDto EvaluateHabit(
        HabitScheduleSpec spec,
        IReadOnlyList<HabitLogPoint> logs,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly today,
        HabitLogDto? todayLogDto = null
    )
    {
        var logByDate = new Dictionary<DateOnly, HabitLogPoint>(logs.Count);
        foreach (var log in logs)
        {
            logByDate[log.LocalDate] = log;
        }

        var earliestLookback = today.AddDays(-365);
        var evalStart = spec.StartDate > earliestLookback ? spec.StartDate : earliestLookback;
        var weekStart = GetMondayOfWeek(today);
        var weeklyTarget = GetWeeklyTargetCount(spec, weekStart);

        if (spec.CadenceType == HabitCadenceType.Unscheduled)
        {
            var weekEndUnsched = weekStart.AddDays(6);
            var weeklyCompletedUnsched = CountPositiveInRange(
                spec,
                logByDate,
                vacations,
                weekStart,
                today < weekEndUnsched ? today : weekEndUnsched,
                today
            );
            var lastRecUnsched = logs.Where(l => l.LocalDate <= today)
                .OrderByDescending(l => l.LocalDate)
                .FirstOrDefault();
            var lastCompUnsched = logs.Where(l =>
                    l.LocalDate <= today
                    && l.Status is HabitLogStatus.Full or HabitLogStatus.MinimumViable
                )
                .OrderByDescending(l => l.LocalDate)
                .Select(l => (DateOnly?)l.LocalDate)
                .FirstOrDefault();

            return new HabitAdherenceSnapshotDto(
                Rolling30DayConsistency: 0,
                Rolling90DayConsistency: 0,
                HabitStrength: 0,
                CurrentStreak: 0,
                BestStreak: 0,
                IsNeverMissTwiceActive: false,
                LastRecordedStatus: lastRecUnsched?.Status,
                LastCompletedDate: lastCompUnsched,
                WeeklyCompletedCount: weeklyCompletedUnsched,
                WeeklyTargetCount: 0,
                IsScheduledToday: false,
                IsOnVacationToday: IsOnVacation(today, vacations),
                TotalFullCount: logs.Count(l => l.Status == HabitLogStatus.Full),
                TotalMinimumViableCount: logs.Count(l => l.Status == HabitLogStatus.MinimumViable),
                TotalPlannedSkipCount: logs.Count(l => l.Status == HabitLogStatus.PlannedSkip),
                TotalSlipCount: logs.Count(l => l.Status == HabitLogStatus.Slipped),
                TodayLog: todayLogDto
            );
        }

        if (evalStart > today)
        {
            return new HabitAdherenceSnapshotDto(
                Rolling30DayConsistency: 0,
                Rolling90DayConsistency: 0,
                HabitStrength: 0,
                CurrentStreak: 0,
                BestStreak: 0,
                IsNeverMissTwiceActive: false,
                LastRecordedStatus: null,
                LastCompletedDate: null,
                WeeklyCompletedCount: 0,
                WeeklyTargetCount: weeklyTarget,
                IsScheduledToday: false,
                IsOnVacationToday: IsOnVacation(today, vacations),
                TotalFullCount: 0,
                TotalMinimumViableCount: 0,
                TotalPlannedSkipCount: 0,
                TotalSlipCount: 0,
                TodayLog: todayLogDto
            );
        }

        var totalFull = logs.Count(l => l.Status == HabitLogStatus.Full);
        var totalMin = logs.Count(l => l.Status == HabitLogStatus.MinimumViable);
        var totalSkip = logs.Count(l => l.Status == HabitLogStatus.PlannedSkip);
        var totalSlip = logs.Count(l => l.Status == HabitLogStatus.Slipped);

        var lastRecorded = logs.Where(l => l.LocalDate <= today)
            .OrderByDescending(l => l.LocalDate)
            .FirstOrDefault();

        var lastCompletedDate = logs.Where(l =>
                l.LocalDate <= today
                && l.Status is HabitLogStatus.Full or HabitLogStatus.MinimumViable
            )
            .OrderByDescending(l => l.LocalDate)
            .Select(l => (DateOnly?)l.LocalDate)
            .FirstOrDefault();

        var weekEnd = weekStart.AddDays(6);
        var weeklyCompleted = CountPositiveInRange(
            spec,
            logByDate,
            vacations,
            weekStart,
            today < weekEnd ? today : weekEnd,
            today
        );

        var isOnVacationToday = IsOnVacation(today, vacations);
        var isScheduledToday =
            !isOnVacationToday
            && (
                spec.CadenceType == HabitCadenceType.TimesPerWeek
                    ? today >= spec.StartDate && weeklyCompleted < weeklyTarget
                    : IsScheduledOnDate(spec, today)
            );

        var rolling30 = ComputeRollingConsistency(spec, logByDate, vacations, today, 30);
        var rolling90 = ComputeRollingConsistency(spec, logByDate, vacations, today, 90);

        var (habitStrength, currentStreak, bestStreak, neverMissTwice) = ComputeMomentumAndStreaks(
            spec,
            logByDate,
            vacations,
            evalStart,
            today
        );

        return new HabitAdherenceSnapshotDto(
            Rolling30DayConsistency: Math.Round(rolling30, 1),
            Rolling90DayConsistency: Math.Round(rolling90, 1),
            HabitStrength: Math.Round(habitStrength, 1),
            CurrentStreak: currentStreak,
            BestStreak: bestStreak,
            IsNeverMissTwiceActive: neverMissTwice,
            LastRecordedStatus: lastRecorded?.Status,
            LastCompletedDate: lastCompletedDate,
            WeeklyCompletedCount: weeklyCompleted,
            WeeklyTargetCount: weeklyTarget,
            IsScheduledToday: isScheduledToday,
            IsOnVacationToday: isOnVacationToday,
            TotalFullCount: totalFull,
            TotalMinimumViableCount: totalMin,
            TotalPlannedSkipCount: totalSkip,
            TotalSlipCount: totalSlip,
            TodayLog: todayLogDto
        );
    }

    public static RampEvaluationResult EvaluateRampSuggestion(
        HabitScheduleSpec spec,
        IReadOnlyList<HabitLogPoint> logs,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly today,
        decimal stepDelta,
        int intervalWeeks,
        decimal? maxTarget,
        DateOnly? lastRampEvaluatedDate
    )
    {
        var currentTarget = spec.TargetValue ?? 0m;
        if (
            spec.CadenceType == HabitCadenceType.Unscheduled
            || currentTarget <= 0m
            || stepDelta <= 0m
            || intervalWeeks < 1
        )
        {
            return new RampEvaluationResult(false, false, currentTarget, currentTarget, 0, "");
        }

        var intervalDays = intervalWeeks * 7;
        var anchor = lastRampEvaluatedDate ?? spec.StartDate;
        if (today.DayNumber - anchor.DayNumber < intervalDays)
        {
            return new RampEvaluationResult(false, false, currentTarget, currentTarget, 0, "");
        }

        var logByDate = logs.GroupBy(l => l.LocalDate).ToDictionary(dg => dg.Key, dg => dg.Last());
        var adherence = ComputeRollingConsistency(spec, logByDate, vacations, today, intervalDays);

        if (adherence >= 85.0 && (!maxTarget.HasValue || currentTarget < maxTarget.Value))
        {
            var next = currentTarget + stepDelta;
            if (maxTarget.HasValue && next > maxTarget.Value)
            {
                next = maxTarget.Value;
            }

            if (next > currentTarget)
            {
                return new RampEvaluationResult(
                    ShouldPropose: true,
                    IsStepUp: true,
                    CurrentTarget: currentTarget,
                    ProposedTarget: next,
                    AdherencePercent: Math.Round(adherence, 1),
                    Rationale: $"Sustained {Math.Round(adherence, 0)}% consistency over the last {intervalWeeks} week(s) — ready to step up from {currentTarget:0.##} to {next:0.##}."
                );
            }
        }

        var shortAdherence = ComputeRollingConsistency(spec, logByDate, vacations, today, 7);
        if (shortAdherence < 50.0 && currentTarget - stepDelta > 0m)
        {
            var eased = Math.Max(stepDelta, currentTarget - stepDelta);
            if (eased < currentTarget)
            {
                return new RampEvaluationResult(
                    ShouldPropose: true,
                    IsStepUp: false,
                    CurrentTarget: currentTarget,
                    ProposedTarget: eased,
                    AdherencePercent: Math.Round(shortAdherence, 1),
                    Rationale: $"Recent 7-day consistency dipped to {Math.Round(shortAdherence, 0)}% — temporarily easing from {currentTarget:0.##} to {eased:0.##} can rebuild momentum."
                );
            }
        }

        return new RampEvaluationResult(false, false, currentTarget, currentTarget, adherence, "");
    }

    private static int GetWeeklyTargetCount(HabitScheduleSpec spec, DateOnly weekStart)
    {
        switch (spec.CadenceType)
        {
            case HabitCadenceType.Unscheduled:
                return 0;
            case HabitCadenceType.Daily:
                return 7;
            case HabitCadenceType.SpecificWeekdays:
                return CountBits(spec.WeekdaysMask ?? CoachWeekdayMask.AllDays);
            case HabitCadenceType.TimesPerWeek:
                return Math.Clamp(spec.TimesPerWeekTarget ?? 3, 1, 7);
            default:
            {
                var count = 0;
                for (var i = 0; i < 7; i++)
                {
                    if (IsScheduledOnDate(spec, weekStart.AddDays(i)))
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    private static int CountBits(int mask)
    {
        var count = 0;
        for (var i = 0; i < 7; i++)
        {
            if ((mask & (1 << i)) != 0)
            {
                count++;
            }
        }

        return Math.Max(1, count);
    }

    public static HabitLogStatus? GetEffectiveStatusForDate(
        HabitScheduleSpec spec,
        IReadOnlyDictionary<DateOnly, HabitLogPoint> logByDate,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly date,
        DateOnly today
    )
    {
        if (logByDate.TryGetValue(date, out var log))
        {
            return log.Status;
        }

        if (IsOnVacation(date, vacations))
        {
            return HabitLogStatus.PlannedSkip;
        }

        if (
            spec.Kind == HabitKind.QuitAvoid
            && spec.AutoCleanMode
            && date >= spec.StartDate
            && date < today
            && IsScheduledOnDate(spec, date)
        )
        {
            return HabitLogStatus.Full;
        }

        return null;
    }

    private static HabitLogStatus? ResolveEffectiveStatus(
        HabitScheduleSpec spec,
        Dictionary<DateOnly, HabitLogPoint> logByDate,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly date,
        DateOnly today
    ) => GetEffectiveStatusForDate(spec, logByDate, vacations, date, today);

    private static int CountPositiveInRange(
        HabitScheduleSpec spec,
        Dictionary<DateOnly, HabitLogPoint> logByDate,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly start,
        DateOnly end,
        DateOnly today
    )
    {
        var count = 0;
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            var eff = ResolveEffectiveStatus(spec, logByDate, vacations, d, today);
            if (eff is HabitLogStatus.Full or HabitLogStatus.MinimumViable)
            {
                count++;
            }
        }

        return count;
    }

    private static double ComputeRollingConsistency(
        HabitScheduleSpec spec,
        Dictionary<DateOnly, HabitLogPoint> logByDate,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly today,
        int windowDays
    )
    {
        var windowStart = today.AddDays(-(windowDays - 1));
        if (spec.StartDate > windowStart)
        {
            windowStart = spec.StartDate;
        }

        if (windowStart > today)
        {
            return 0;
        }

        if (spec.CadenceType == HabitCadenceType.TimesPerWeek)
        {
            var totalTarget = 0.0;
            var totalCompleted = 0.0;
            var weeklyTarget = Math.Clamp(spec.TimesPerWeekTarget ?? 3, 1, 7);

            var cursor = GetMondayOfWeek(windowStart);
            while (cursor <= today)
            {
                var wkStart = cursor < windowStart ? windowStart : cursor;
                var wkEnd = cursor.AddDays(6) > today ? today : cursor.AddDays(6);

                var activeDays = 0;
                var positives = 0;
                for (var d = wkStart; d <= wkEnd; d = d.AddDays(1))
                {
                    var eff = ResolveEffectiveStatus(spec, logByDate, vacations, d, today);
                    if (eff == HabitLogStatus.PlannedSkip)
                    {
                        continue;
                    }

                    activeDays++;
                    if (eff is HabitLogStatus.Full or HabitLogStatus.MinimumViable)
                    {
                        positives++;
                    }
                }

                if (activeDays > 0)
                {
                    var proratedTarget = Math.Min(
                        activeDays,
                        Math.Max(1.0, Math.Round(weeklyTarget * (activeDays / 7.0)))
                    );
                    totalTarget += proratedTarget;
                    totalCompleted += Math.Min(positives, proratedTarget);
                }

                cursor = cursor.AddDays(7);
            }

            return totalTarget <= 0
                ? 0
                : Math.Clamp((totalCompleted / totalTarget) * 100.0, 0, 100);
        }

        var eligible = 0;
        var positive = 0;
        for (var d = windowStart; d <= today; d = d.AddDays(1))
        {
            if (!IsScheduledOnDate(spec, d))
            {
                continue;
            }

            var eff = ResolveEffectiveStatus(spec, logByDate, vacations, d, today);
            if (eff == HabitLogStatus.PlannedSkip)
            {
                continue;
            }

            // Do not penalize today if unlogged yet or still in progress
            if (d == today && eff is null or HabitLogStatus.InProgress)
            {
                continue;
            }

            eligible++;
            if (eff is HabitLogStatus.Full or HabitLogStatus.MinimumViable)
            {
                positive++;
            }
        }

        return eligible == 0 ? 0 : Math.Clamp(((double)positive / eligible) * 100.0, 0, 100);
    }

    private static (
        double HabitStrength,
        int CurrentStreak,
        int BestStreak,
        bool IsNeverMissTwiceActive
    ) ComputeMomentumAndStreaks(
        HabitScheduleSpec spec,
        Dictionary<DateOnly, HabitLogPoint> logByDate,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly evalStart,
        DateOnly today
    )
    {
        if (spec.CadenceType == HabitCadenceType.TimesPerWeek)
        {
            return ComputeTimesPerWeekMomentum(spec, logByDate, vacations, evalStart, today);
        }

        var strengthStart = today.AddDays(-89);
        if (evalStart > strengthStart)
        {
            strengthStart = evalStart;
        }

        double strength = 0;
        var currentStreak = 0;
        var bestStreak = 0;
        var lastPastScheduledWasMiss = false;

        for (var d = evalStart; d <= today; d = d.AddDays(1))
        {
            if (!IsScheduledOnDate(spec, d))
            {
                if (
                    logByDate.TryGetValue(d, out var offLog)
                    && offLog.Status is HabitLogStatus.Full or HabitLogStatus.MinimumViable
                )
                {
                    if (d >= strengthStart)
                    {
                        var val = offLog.Status == HabitLogStatus.Full ? 100.0 : 85.0;
                        strength = (1 - StrengthAlpha) * strength + StrengthAlpha * val;
                    }
                }
                continue;
            }

            var eff = ResolveEffectiveStatus(spec, logByDate, vacations, d, today);

            if (eff == HabitLogStatus.PlannedSkip)
            {
                continue;
            }

            if (d == today && eff is null or HabitLogStatus.InProgress)
            {
                continue;
            }

            if (eff is HabitLogStatus.Full or HabitLogStatus.MinimumViable)
            {
                currentStreak++;
                if (currentStreak > bestStreak)
                {
                    bestStreak = currentStreak;
                }

                lastPastScheduledWasMiss = false;

                if (d >= strengthStart)
                {
                    var score = eff == HabitLogStatus.Full ? 100.0 : 85.0;
                    strength = (1 - StrengthAlpha) * strength + StrengthAlpha * score;
                }
            }
            else
            {
                currentStreak = 0;
                if (d < today)
                {
                    lastPastScheduledWasMiss = true;
                }

                if (d >= strengthStart)
                {
                    strength = (1 - StrengthAlpha) * strength;
                }
            }
        }

        var todayEff = ResolveEffectiveStatus(spec, logByDate, vacations, today, today);
        var todayAlreadySaved =
            todayEff
            is HabitLogStatus.Full
                or HabitLogStatus.MinimumViable
                or HabitLogStatus.PlannedSkip;
        var isNeverMissTwiceActive =
            lastPastScheduledWasMiss
            && !todayAlreadySaved
            && IsScheduledOnDate(spec, today)
            && !IsOnVacation(today, vacations);

        return (Math.Clamp(strength, 0, 100), currentStreak, bestStreak, isNeverMissTwiceActive);
    }

    private static (
        double HabitStrength,
        int CurrentStreak,
        int BestStreak,
        bool IsNeverMissTwiceActive
    ) ComputeTimesPerWeekMomentum(
        HabitScheduleSpec spec,
        Dictionary<DateOnly, HabitLogPoint> logByDate,
        IReadOnlyList<VacationWindow> vacations,
        DateOnly evalStart,
        DateOnly today
    )
    {
        var weeklyTarget = Math.Clamp(spec.TimesPerWeekTarget ?? 3, 1, 7);
        var cursor = GetMondayOfWeek(evalStart);
        var currentWeekMonday = GetMondayOfWeek(today);

        double strength = 0;
        var currentWeekStreak = 0;
        var bestWeekStreak = 0;
        var previousWeekMissed = false;

        while (cursor <= currentWeekMonday)
        {
            var wkStart = cursor < evalStart ? evalStart : cursor;
            var wkEnd = cursor.AddDays(6) > today ? today : cursor.AddDays(6);

            var activeDays = 0;
            var positives = 0;
            var fulls = 0;

            for (var d = wkStart; d <= wkEnd; d = d.AddDays(1))
            {
                var eff = ResolveEffectiveStatus(spec, logByDate, vacations, d, today);
                if (eff == HabitLogStatus.PlannedSkip)
                {
                    continue;
                }

                activeDays++;
                if (eff == HabitLogStatus.Full)
                {
                    positives++;
                    fulls++;
                }
                else if (eff == HabitLogStatus.MinimumViable)
                {
                    positives++;
                }
            }

            if (activeDays == 0)
            {
                cursor = cursor.AddDays(7);
                continue;
            }

            var isCurrentWeek = cursor == currentWeekMonday;
            var needed = Math.Min(
                activeDays,
                Math.Max(1, (int)Math.Round(weeklyTarget * (activeDays / 7.0)))
            );

            if (positives >= needed)
            {
                currentWeekStreak++;
                if (currentWeekStreak > bestWeekStreak)
                {
                    bestWeekStreak = currentWeekStreak;
                }

                previousWeekMissed = false;
                var quality = positives > 0 && fulls < positives ? 90.0 : 100.0;
                strength = (1 - 0.25) * strength + 0.25 * quality;
            }
            else if (!isCurrentWeek)
            {
                currentWeekStreak = 0;
                previousWeekMissed = true;
                var partial = Math.Min(100.0, (positives / (double)needed) * 100.0);
                strength = (1 - 0.25) * strength + 0.25 * partial;
            }

            cursor = cursor.AddDays(7);
        }

        var todayEff = ResolveEffectiveStatus(spec, logByDate, vacations, today, today);
        var currentWeekPositives = CountPositiveInRange(
            spec,
            logByDate,
            vacations,
            currentWeekMonday,
            today,
            today
        );
        var neverMissTwice =
            previousWeekMissed
            && currentWeekPositives < weeklyTarget
            && todayEff is null or HabitLogStatus.InProgress
            && !IsOnVacation(today, vacations);

        return (Math.Clamp(strength, 0, 100), currentWeekStreak, bestWeekStreak, neverMissTwice);
    }
}
