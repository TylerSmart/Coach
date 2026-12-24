using App.Core.Coach;

namespace App.Core.Scheduling;

public sealed record ScheduleBusyInterval(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string SourceTitle,
    int BufferMinutes = 0,
    string? CalendarSourceKey = null,
    string? EventInstanceKey = null
);

public sealed record ScheduleTimeWindow(TimeOnly StartLocal, TimeOnly? EndLocal);

public sealed record ScheduleCandidate(
    string ItemType,
    Guid ItemId,
    Guid? HabitId,
    Guid? RoutineStackId,
    Guid? GoalMilestoneId,
    string Title,
    int EstimatedMinutes,
    int BufferMinutes,
    TimeOnly? PreferredWindowStartLocal,
    TimeOnly? PreferredWindowEndLocal,
    int PriorityRank,
    IReadOnlyList<ScheduleTimeWindow>? PreferredWindows = null,
    IReadOnlySet<string>? ApplicableCalendarSourceKeys = null
);

public sealed record ProposedSlotPlacement(
    ScheduleCandidate Candidate,
    DateOnly LocalDate,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc
);

public sealed record ScheduleProposalOutput(
    IReadOnlyList<ProposedSlotPlacement> Placements,
    IReadOnlyList<UnplacedScheduleItemDto> Unplaced
);

/// <summary>
/// Pure deterministic slot-fitting and conflict detection engine.
/// </summary>
public static class DeterministicScheduler
{
    public static ScheduleProposalOutput ProposeSlotsForDay(
        DateOnly localDate,
        TimeZoneInfo timeZone,
        TimeOnly activeDayStart,
        TimeOnly activeDayEnd,
        EnergyPeakWindow energyPeak,
        IReadOnlyList<ScheduleBusyInterval> existingBusy,
        IReadOnlyList<ScheduleCandidate> candidates
    )
    {
        var dayStartUtc = LocalToUtc(localDate, activeDayStart, timeZone);
        var dayEndUtc = LocalToUtc(localDate, activeDayEnd, timeZone);
        if (dayEndUtc <= dayStartUtc)
        {
            dayEndUtc = dayStartUtc.AddHours(12);
        }

        var existingBusyIntervals = existingBusy
            .Select(b =>
                (
                    Start: b.StartUtc.AddMinutes(-Math.Max(0, b.BufferMinutes)),
                    End: b.EndUtc.AddMinutes(Math.Max(0, b.BufferMinutes)),
                    b.CalendarSourceKey
                )
            )
            .ToList();
        var placedBusy = new List<(DateTimeOffset Start, DateTimeOffset End)>();

        var placements = new List<ProposedSlotPlacement>();
        var unplaced = new List<UnplacedScheduleItemDto>();

        var orderedCandidates = candidates
            .OrderBy(c => c.PriorityRank)
            .ThenBy(c =>
            {
                var windows = GetEffectivePreferredWindows(c);
                return windows.Count > 0 ? windows.Min(w => w.StartLocal) : activeDayStart;
            })
            .ThenBy(c => c.EstimatedMinutes);

        var (peakStart, peakEnd) = GetEnergyPeakRange(energyPeak, activeDayStart, activeDayEnd);

        foreach (var candidate in orderedCandidates)
        {
            var durationMins = Math.Clamp(candidate.EstimatedMinutes, 5, 480);
            DateTimeOffset? chosenStart = null;
            var candidateBusy = existingBusyIntervals
                .Where(b =>
                    b.CalendarSourceKey is null
                    || candidate.ApplicableCalendarSourceKeys is null
                    || candidate.ApplicableCalendarSourceKeys.Contains(b.CalendarSourceKey)
                )
                .Select(b => (b.Start, b.End))
                .Concat(placedBusy)
                .OrderBy(b => b.Start)
                .ToList();

            // 1. Try candidate's explicit preferred windows in priority order
            var preferredWindows = GetEffectivePreferredWindows(candidate);
            foreach (var window in preferredWindows)
            {
                var prefStartTime =
                    window.StartLocal < activeDayStart ? activeDayStart : window.StartLocal;
                TimeOnly prefEndTime;
                if (window.EndLocal.HasValue)
                {
                    if (window.EndLocal.Value <= prefStartTime)
                    {
                        continue;
                    }
                    prefEndTime = window.EndLocal.Value;
                }
                else
                {
                    prefEndTime = activeDayEnd;
                    if (prefEndTime <= prefStartTime)
                    {
                        continue;
                    }
                }

                var prefStartUtc = LocalToUtc(localDate, prefStartTime, timeZone);
                var prefEndUtc = LocalToUtc(localDate, prefEndTime, timeZone);
                chosenStart = FindFirstFreeSlot(
                    prefStartUtc,
                    prefEndUtc,
                    durationMins,
                    candidate.BufferMinutes,
                    candidateBusy
                );
                if (chosenStart.HasValue)
                {
                    break;
                }
            }

            // 2. Try user's Energy Peak window before full-day scan
            if (!chosenStart.HasValue)
            {
                var peakStartUtc = LocalToUtc(localDate, peakStart, timeZone);
                var peakEndUtc = LocalToUtc(localDate, peakEnd, timeZone);
                chosenStart = FindFirstFreeSlot(
                    peakStartUtc,
                    peakEndUtc,
                    durationMins,
                    candidate.BufferMinutes,
                    candidateBusy
                );
            }

            // 3. Full active-day scan
            if (!chosenStart.HasValue)
            {
                chosenStart = FindFirstFreeSlot(
                    dayStartUtc,
                    dayEndUtc,
                    durationMins,
                    candidate.BufferMinutes,
                    candidateBusy
                );
            }

            if (chosenStart.HasValue)
            {
                var slotStart = chosenStart.Value;
                var slotEnd = slotStart.AddMinutes(durationMins);
                placements.Add(new ProposedSlotPlacement(candidate, localDate, slotStart, slotEnd));
                placedBusy.Add(
                    (
                        slotStart.AddMinutes(-candidate.BufferMinutes),
                        slotEnd.AddMinutes(candidate.BufferMinutes)
                    )
                );
            }
            else
            {
                unplaced.Add(
                    new UnplacedScheduleItemDto(
                        candidate.ItemType,
                        candidate.ItemId,
                        candidate.Title,
                        durationMins,
                        "No contiguous open window fits within active hours on this day."
                    )
                );
            }
        }

        return new ScheduleProposalOutput(placements, unplaced);
    }

    public static (
        DateOnly LocalDate,
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc
    )? FindNextOpenSlotAcrossDays(
        DateOnly startDate,
        int searchDays,
        TimeZoneInfo timeZone,
        TimeOnly activeDayStart,
        TimeOnly activeDayEnd,
        int durationMinutes,
        int bufferMinutes,
        DateTimeOffset minimumStartUtc,
        Func<DateOnly, IReadOnlyList<ScheduleBusyInterval>> getBusyForDate,
        IReadOnlyList<ScheduleTimeWindow>? preferredWindows = null,
        Func<DateOnly, bool>? isDateAllowed = null
    )
    {
        var duration = Math.Clamp(durationMinutes, 5, 480);
        var dayEntries =
            new List<(
                DateOnly Date,
                DateTimeOffset DayStartUtc,
                DateTimeOffset DayEndUtc,
                List<(DateTimeOffset Start, DateTimeOffset End)> Busy
            )>();

        for (var d = 0; d < Math.Max(1, searchDays); d++)
        {
            var date = startDate.AddDays(d);
            if (isDateAllowed is not null && !isDateAllowed(date))
            {
                continue;
            }

            var windowStart = LocalToUtc(date, activeDayStart, timeZone);
            if (windowStart < minimumStartUtc)
            {
                windowStart = RoundUpToNextQuarterHour(minimumStartUtc);
            }

            var windowEnd = LocalToUtc(date, activeDayEnd, timeZone);
            if (windowEnd <= windowStart)
            {
                continue;
            }

            var busy = getBusyForDate(date)
                .Select(b =>
                    (
                        Start: b.StartUtc.AddMinutes(-Math.Max(0, b.BufferMinutes)),
                        End: b.EndUtc.AddMinutes(Math.Max(0, b.BufferMinutes))
                    )
                )
                .OrderBy(b => b.Start)
                .ToList();

            dayEntries.Add((date, windowStart, windowEnd, busy));
        }

        if (preferredWindows is { Count: > 0 })
        {
            foreach (var entry in dayEntries)
            {
                foreach (var window in preferredWindows)
                {
                    var prefStartTime =
                        window.StartLocal < activeDayStart ? activeDayStart : window.StartLocal;
                    var prefEndTime = window.EndLocal ?? activeDayEnd;
                    if (prefEndTime > activeDayEnd)
                    {
                        prefEndTime = activeDayEnd;
                    }
                    if (prefEndTime <= prefStartTime)
                    {
                        continue;
                    }

                    var prefStartUtc = LocalToUtc(entry.Date, prefStartTime, timeZone);
                    if (prefStartUtc < entry.DayStartUtc)
                    {
                        prefStartUtc = entry.DayStartUtc;
                    }

                    var prefEndUtc = LocalToUtc(entry.Date, prefEndTime, timeZone);
                    if (prefEndUtc > entry.DayEndUtc)
                    {
                        prefEndUtc = entry.DayEndUtc;
                    }

                    if (prefEndUtc <= prefStartUtc)
                    {
                        continue;
                    }

                    var foundPreferred = FindFirstFreeSlot(
                        prefStartUtc,
                        prefEndUtc,
                        duration,
                        bufferMinutes,
                        entry.Busy
                    );
                    if (foundPreferred.HasValue)
                    {
                        return (
                            entry.Date,
                            foundPreferred.Value,
                            foundPreferred.Value.AddMinutes(duration)
                        );
                    }
                }
            }
        }

        foreach (var entry in dayEntries)
        {
            var found = FindFirstFreeSlot(
                entry.DayStartUtc,
                entry.DayEndUtc,
                duration,
                bufferMinutes,
                entry.Busy
            );
            if (found.HasValue)
            {
                return (entry.Date, found.Value, found.Value.AddMinutes(duration));
            }
        }

        return null;
    }

    public static string? FindConflictReason(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        IReadOnlyList<ScheduleBusyInterval> busyIntervals
    )
    {
        foreach (var b in busyIntervals)
        {
            if (startUtc < b.EndUtc && endUtc > b.StartUtc)
            {
                return $"Overlaps with \"{b.SourceTitle}\"";
            }
        }

        return null;
    }

    private static IReadOnlyList<ScheduleTimeWindow> GetEffectivePreferredWindows(
        ScheduleCandidate candidate
    )
    {
        if (candidate.PreferredWindows is { Count: > 0 })
        {
            return candidate.PreferredWindows;
        }

        if (candidate.PreferredWindowStartLocal.HasValue)
        {
            return
            [
                new ScheduleTimeWindow(
                    candidate.PreferredWindowStartLocal.Value,
                    candidate.PreferredWindowEndLocal
                ),
            ];
        }

        return [];
    }

    public static DateTimeOffset LocalToUtc(DateOnly date, TimeOnly time, TimeZoneInfo timeZone)
    {
        var local = date.ToDateTime(time);
        var offset = timeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private static DateTimeOffset? FindFirstFreeSlot(
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        int durationMinutes,
        int bufferMinutes,
        List<(DateTimeOffset Start, DateTimeOffset End)> sortedBusy
    )
    {
        if (windowEndUtc - windowStartUtc < TimeSpan.FromMinutes(durationMinutes))
        {
            return null;
        }

        var cursor = windowStartUtc;
        var span = TimeSpan.FromMinutes(durationMinutes);

        foreach (var interval in sortedBusy)
        {
            var effectiveStart = interval.Start.AddMinutes(-bufferMinutes);
            var effectiveEnd = interval.End.AddMinutes(bufferMinutes);

            if (effectiveEnd <= cursor)
            {
                continue;
            }

            if (cursor + span <= effectiveStart && cursor + span <= windowEndUtc)
            {
                return cursor;
            }

            if (effectiveEnd > cursor)
            {
                cursor = effectiveEnd;
            }

            if (cursor + span > windowEndUtc)
            {
                return null;
            }
        }

        return cursor + span <= windowEndUtc ? cursor : null;
    }

    private static (TimeOnly Start, TimeOnly End) GetEnergyPeakRange(
        EnergyPeakWindow peak,
        TimeOnly activeStart,
        TimeOnly activeEnd
    )
    {
        var (rawStart, rawEnd) = peak switch
        {
            EnergyPeakWindow.Morning => (new TimeOnly(6, 0), new TimeOnly(11, 30)),
            EnergyPeakWindow.Midday => (new TimeOnly(11, 0), new TimeOnly(14, 0)),
            EnergyPeakWindow.Afternoon => (new TimeOnly(13, 30), new TimeOnly(17, 30)),
            EnergyPeakWindow.Evening => (new TimeOnly(17, 30), new TimeOnly(22, 0)),
            _ => (activeStart, activeEnd),
        };

        var start = rawStart < activeStart ? activeStart : rawStart;
        var end = rawEnd > activeEnd ? activeEnd : rawEnd;
        return end > start ? (start, end) : (activeStart, activeEnd);
    }

    private static DateTimeOffset RoundUpToNextQuarterHour(DateTimeOffset dt)
    {
        var mins = (15 - (dt.Minute % 15)) % 15;
        if (mins == 0 && (dt.Second > 0 || dt.Millisecond > 0))
        {
            mins = 15;
        }

        var trimmed = new DateTimeOffset(
            dt.Year,
            dt.Month,
            dt.Day,
            dt.Hour,
            dt.Minute,
            0,
            dt.Offset
        );
        return trimmed.AddMinutes(mins);
    }
}
