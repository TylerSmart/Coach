using App.Core.Coach;
using App.Core.Scheduling;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class DeterministicSchedulerTests
{
    [TestMethod]
    public void ProposeSlotsForDay_AvoidsBusyEventsAndRespectsPreferredWindows()
    {
        var day = new DateOnly(2026, 12, 22);
        var busyStart = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        var busyEnd = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

        var candidates = new List<ScheduleCandidate>
        {
            new(
                "Habit",
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                null,
                "Morning Walk",
                30,
                5,
                new TimeOnly(9, 0),
                new TimeOnly(11, 30),
                1
            ),
            new(
                "Habit",
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                null,
                "Afternoon Read",
                45,
                0,
                null,
                null,
                2
            ),
        };

        var result = DeterministicScheduler.ProposeSlotsForDay(
            day,
            TimeZoneInfo.Utc,
            new TimeOnly(8, 0),
            new TimeOnly(18, 0),
            EnergyPeakWindow.Afternoon,
            [new ScheduleBusyInterval(busyStart, busyEnd, "All Hands Meeting")],
            candidates
        );

        Assert.HasCount(2, result.Placements);
        Assert.HasCount(0, result.Unplaced);

        // Morning Walk should avoid 09:00-10:00 (plus 5m buffer -> starts at 10:05)
        var morningPlacement = result.Placements.Single(p => p.Candidate.Title == "Morning Walk");
        Assert.IsTrue(morningPlacement.StartUtc >= busyEnd.AddMinutes(5));

        // Afternoon Read prefers EnergyPeakWindow.Afternoon (starts at 13:30)
        var readPlacement = result.Placements.Single(p => p.Candidate.Title == "Afternoon Read");
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 22, 13, 30, 0, TimeSpan.Zero),
            readPlacement.StartUtc
        );
    }

    [TestMethod]
    public void ProposeSlotsForDay_ReportsUnplacedWhenActiveDayIsFull()
    {
        var day = new DateOnly(2026, 12, 22);
        var fullDayBusy = new ScheduleBusyInterval(
            new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 22, 18, 0, 0, TimeSpan.Zero),
            "Offsite Workshop"
        );

        var candidate = new ScheduleCandidate(
            "Habit",
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            null,
            "60m Strength Training",
            60,
            5,
            null,
            null,
            1
        );

        var result = DeterministicScheduler.ProposeSlotsForDay(
            day,
            TimeZoneInfo.Utc,
            new TimeOnly(8, 0),
            new TimeOnly(18, 0),
            EnergyPeakWindow.Morning,
            [fullDayBusy],
            [candidate]
        );

        Assert.HasCount(0, result.Placements);
        Assert.HasCount(1, result.Unplaced);
        Assert.AreEqual("60m Strength Training", result.Unplaced[0].Title);
    }

    [TestMethod]
    public void ProposeSlotsForDay_FallsBackToSecondPreferredWindowWhenFirstIsBusy()
    {
        var day = new DateOnly(2026, 12, 22);
        var morningBusy = new ScheduleBusyInterval(
            new DateTimeOffset(2026, 12, 22, 6, 30, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 22, 8, 30, 0, TimeSpan.Zero),
            "Morning Meetings"
        );

        var candidate = new ScheduleCandidate(
            "Habit",
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            null,
            "Journal & Mobility",
            30,
            5,
            new TimeOnly(6, 30),
            new TimeOnly(8, 0),
            1,
            PreferredWindows:
            [
                new ScheduleTimeWindow(new TimeOnly(6, 30), new TimeOnly(8, 0)),
                new ScheduleTimeWindow(new TimeOnly(21, 0), new TimeOnly(22, 30)),
            ]
        );

        var result = DeterministicScheduler.ProposeSlotsForDay(
            day,
            TimeZoneInfo.Utc,
            new TimeOnly(6, 0),
            new TimeOnly(22, 0),
            EnergyPeakWindow.Afternoon,
            [morningBusy],
            [candidate]
        );

        Assert.HasCount(1, result.Placements);
        Assert.HasCount(0, result.Unplaced);
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 22, 21, 0, 0, TimeSpan.Zero),
            result.Placements[0].StartUtc
        );
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 22, 21, 30, 0, TimeSpan.Zero),
            result.Placements[0].EndUtc
        );
    }

    [TestMethod]
    public void ProposeSlotsForDay_InAmericaDenver_Places7To8PmWindowAtLocal7To8Pm()
    {
        var denver = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var day = new DateOnly(2026, 12, 22); // MST (UTC-7)

        var candidate = new ScheduleCandidate(
            ItemType: "Habit",
            ItemId: Guid.NewGuid(),
            HabitId: Guid.NewGuid(),
            RoutineStackId: null,
            GoalMilestoneId: null,
            Title: "Evening Mobility",
            EstimatedMinutes: 60,
            BufferMinutes: 30,
            PreferredWindowStartLocal: new TimeOnly(19, 0),
            PreferredWindowEndLocal: new TimeOnly(20, 0),
            PriorityRank: 1,
            PreferredWindows: [new ScheduleTimeWindow(new TimeOnly(19, 0), new TimeOnly(20, 0))]
        );

        var result = DeterministicScheduler.ProposeSlotsForDay(
            day,
            denver,
            new TimeOnly(6, 0),
            new TimeOnly(22, 0),
            EnergyPeakWindow.Evening,
            [],
            [candidate]
        );

        Assert.HasCount(1, result.Placements);
        Assert.HasCount(0, result.Unplaced);
        // 7:00 PM - 8:00 PM America/Denver (UTC-7) == 02:00 - 03:00 UTC next day
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 23, 2, 0, 0, TimeSpan.Zero),
            result.Placements[0].StartUtc
        );
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 23, 3, 0, 0, TimeSpan.Zero),
            result.Placements[0].EndUtc
        );
    }

    [TestMethod]
    public void ProposeSlotsForDay_FiltersBusyIntervalsByApplicableCalendarSourceKeys()
    {
        var day = new DateOnly(2026, 12, 22);
        var spouseBusy = new ScheduleBusyInterval(
            StartUtc: new DateTimeOffset(2026, 12, 22, 19, 0, 0, TimeSpan.Zero),
            EndUtc: new DateTimeOffset(2026, 12, 22, 20, 0, 0, TimeSpan.Zero),
            SourceTitle: "Spouse Evening Class",
            BufferMinutes: 0,
            CalendarSourceKey: "google:wife@example.com"
        );

        var personalCandidate = new ScheduleCandidate(
            ItemType: "Habit",
            ItemId: Guid.NewGuid(),
            HabitId: Guid.NewGuid(),
            RoutineStackId: null,
            GoalMilestoneId: null,
            Title: "Personal Reading",
            EstimatedMinutes: 60,
            BufferMinutes: 0,
            PreferredWindowStartLocal: new TimeOnly(19, 0),
            PreferredWindowEndLocal: new TimeOnly(20, 0),
            PriorityRank: 1,
            PreferredWindows: [new ScheduleTimeWindow(new TimeOnly(19, 0), new TimeOnly(20, 0))],
            ApplicableCalendarSourceKeys: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "google:primary",
            }
        );

        var climbingCandidate = new ScheduleCandidate(
            ItemType: "Habit",
            ItemId: Guid.NewGuid(),
            HabitId: Guid.NewGuid(),
            RoutineStackId: null,
            GoalMilestoneId: null,
            Title: "Rock Climbing",
            EstimatedMinutes: 60,
            BufferMinutes: 0,
            PreferredWindowStartLocal: new TimeOnly(19, 0),
            PreferredWindowEndLocal: new TimeOnly(20, 0),
            PriorityRank: 1,
            PreferredWindows: [new ScheduleTimeWindow(new TimeOnly(19, 0), new TimeOnly(20, 0))],
            ApplicableCalendarSourceKeys: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "google:primary",
                "google:wife@example.com",
            }
        );

        var personalResult = DeterministicScheduler.ProposeSlotsForDay(
            day,
            TimeZoneInfo.Utc,
            new TimeOnly(19, 0),
            new TimeOnly(20, 0),
            EnergyPeakWindow.Evening,
            [spouseBusy],
            [personalCandidate]
        );
        Assert.HasCount(1, personalResult.Placements);
        Assert.HasCount(0, personalResult.Unplaced);

        var climbingResult = DeterministicScheduler.ProposeSlotsForDay(
            day,
            TimeZoneInfo.Utc,
            new TimeOnly(19, 0),
            new TimeOnly(20, 0),
            EnergyPeakWindow.Evening,
            [spouseBusy],
            [climbingCandidate]
        );
        Assert.HasCount(0, climbingResult.Placements);
        Assert.HasCount(1, climbingResult.Unplaced);
    }

    [TestMethod]
    public void FindNextOpenSlotAcrossDays_PrefersPreferredWindowOnLaterDayAndHonorsAllowedDateFilter()
    {
        var day1 = new DateOnly(2026, 12, 22);
        var day1EveningBusy = new ScheduleBusyInterval(
            StartUtc: new DateTimeOffset(2026, 12, 22, 18, 0, 0, TimeSpan.Zero),
            EndUtc: new DateTimeOffset(2026, 12, 22, 21, 0, 0, TimeSpan.Zero),
            SourceTitle: "Evening Event"
        );

        // Day 1 is free all morning/afternoon, but preferred evening window 18:00-20:00 is free on Day 2
        var preferredSlot = DeterministicScheduler.FindNextOpenSlotAcrossDays(
            startDate: day1,
            searchDays: 4,
            timeZone: TimeZoneInfo.Utc,
            activeDayStart: new TimeOnly(8, 0),
            activeDayEnd: new TimeOnly(22, 0),
            durationMinutes: 45,
            bufferMinutes: 0,
            minimumStartUtc: new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero),
            getBusyForDate: date => date == day1 ? [day1EveningBusy] : [],
            preferredWindows: [new ScheduleTimeWindow(new TimeOnly(18, 0), new TimeOnly(20, 0))]
        );

        Assert.IsTrue(preferredSlot.HasValue);
        Assert.AreEqual(day1.AddDays(1), preferredSlot.Value.LocalDate);
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 23, 18, 0, 0, TimeSpan.Zero),
            preferredSlot.Value.StartUtc
        );

        // Skip Day 2 explicitly via isDateAllowed -> should land on Day 3 18:00
        var allowedSlot = DeterministicScheduler.FindNextOpenSlotAcrossDays(
            startDate: day1,
            searchDays: 4,
            timeZone: TimeZoneInfo.Utc,
            activeDayStart: new TimeOnly(8, 0),
            activeDayEnd: new TimeOnly(22, 0),
            durationMinutes: 45,
            bufferMinutes: 0,
            minimumStartUtc: new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero),
            getBusyForDate: date => date == day1 ? [day1EveningBusy] : [],
            preferredWindows: [new ScheduleTimeWindow(new TimeOnly(18, 0), new TimeOnly(20, 0))],
            isDateAllowed: d => d != day1.AddDays(1)
        );

        Assert.IsTrue(allowedSlot.HasValue);
        Assert.AreEqual(day1.AddDays(2), allowedSlot.Value.LocalDate);
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 24, 18, 0, 0, TimeSpan.Zero),
            allowedSlot.Value.StartUtc
        );
    }
}
