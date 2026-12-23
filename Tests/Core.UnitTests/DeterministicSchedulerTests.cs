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
}
