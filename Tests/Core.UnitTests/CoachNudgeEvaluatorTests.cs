using App.Core.Analytics;
using App.Core.Coach;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class CoachNudgeEvaluatorTests
{
    private static UserCoachPreferencesDto CreatePrefs(
        string? quietStart = "22:30",
        string? quietEnd = "06:30",
        bool enableAtRisk = true,
        bool aiEnabled = true,
        bool enableMorningMotivation = true,
        string morningMotivationTimeLocal = "07:00",
        DateOnly? lastMorningMotivationLocalDate = null
    ) =>
        new(
            TimeZoneId: "America/Denver",
            ActiveDayStartLocal: "07:00",
            ActiveDayEndLocal: "22:00",
            QuietHoursStartLocal: quietStart,
            QuietHoursEndLocal: quietEnd,
            EnergyPeakWindow: EnergyPeakWindow.Morning,
            AiEnabled: aiEnabled,
            PersonaPreset: CoachPersonaPreset.SupportivePragmatic,
            PersonalContextNote: null,
            EnableAtRiskNudgePush: enableAtRisk,
            EnableCalendarConflictPush: true,
            EnableWeeklyBriefPush: true,
            DefaultBufferMinutes: 5,
            ModifiedAt: DateTimeOffset.UtcNow,
            AutoProposeScheduleEnabled: true,
            AutoProposeHorizonDays: 7,
            AutoProposeTimeLocal: "07:00",
            EnableAutoProposePush: true,
            LastAutoProposedLocalDate: null,
            LastAutoProposedAtUtc: null,
            EnableMorningMotivationPush: enableMorningMotivation,
            MorningMotivationTimeLocal: morningMotivationTimeLocal,
            LastMorningMotivationLocalDate: lastMorningMotivationLocalDate
        );

    [TestMethod]
    public void IsWithinQuietHours_HandlesOvernightAndDaytimeWindowsAccurately()
    {
        Assert.IsTrue(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(23, 0), "22:30", "06:30")
        );
        Assert.IsTrue(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(5, 45), "22:30", "06:30")
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(6, 30), "22:30", "06:30")
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(14, 0), "22:30", "06:30")
        );

        Assert.IsTrue(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(13, 15), "13:00", "15:00")
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(15, 0), "13:00", "15:00")
        );
    }

    [TestMethod]
    public void DetermineDueNudges_RespectsQuietHours_AndMutedPerHabitFlags()
    {
        var userId = Guid.NewGuid();
        var today = new DateOnly(2026, 12, 22);
        var habits = new List<HabitNudgeCandidate>
        {
            new(Guid.NewGuid(), "Muted Evening Stretch", IsMutedForPush: true, true, false, true),
            new(Guid.NewGuid(), "Active Reading", IsMutedForPush: false, true, false, true),
        };

        // Quiet hours suppress all nudges
        var suppressed = CoachNudgeEvaluator.DetermineDueNudges(
            userId,
            today,
            new TimeOnly(23, 0),
            CreatePrefs("22:30", "06:30"),
            habits
        );
        Assert.IsEmpty(suppressed);

        // Outside quiet hours: muted habit skipped, unmuted Never-Miss-Twice fires
        var due = CoachNudgeEvaluator.DetermineDueNudges(
            userId,
            today,
            new TimeOnly(20, 40),
            CreatePrefs("22:30", "06:30"),
            habits
        );

        Assert.HasCount(1, due);
        Assert.IsTrue(due.Any(d => d.Title.Contains("Active Reading", StringComparison.Ordinal)));
        Assert.IsFalse(due.Any(d => d.Title.Contains("Muted", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void DetermineDueNudges_SuppressesAtRiskAndNeverMissTwice_WhenHabitHasUpcomingScheduledBlockToday()
    {
        var userId = Guid.NewGuid();
        var today = new DateOnly(2026, 12, 24);
        var prefs = CreatePrefs("22:30", "06:30");

        // At 7:05 PM, both habits are scheduled at 9:45 PM later tonight -> zero nudges
        var scheduledOnly = new List<HabitNudgeCandidate>
        {
            new(
                Guid.NewGuid(),
                "Evening Stretch",
                IsMutedForPush: false,
                IsScheduledToday: true,
                HasLoggedToday: false,
                IsNeverMissTwiceActive: false,
                HasUpcomingScheduledBlockToday: true
            ),
            new(
                Guid.NewGuid(),
                "Evening Reading",
                IsMutedForPush: false,
                IsScheduledToday: true,
                HasLoggedToday: false,
                IsNeverMissTwiceActive: true,
                HasUpcomingScheduledBlockToday: true
            ),
        };

        var suppressedAll = CoachNudgeEvaluator.DetermineDueNudges(
            userId,
            today,
            new TimeOnly(19, 5),
            prefs,
            scheduledOnly
        );
        Assert.IsEmpty(suppressedAll);

        // If an unscheduled habit exists alongside the 9:45 PM habit, only the unscheduled one triggers
        var mixed = new List<HabitNudgeCandidate>
        {
            scheduledOnly[0],
            new(
                Guid.NewGuid(),
                "Hydrate 8 Cups",
                IsMutedForPush: false,
                IsScheduledToday: true,
                HasLoggedToday: false,
                IsNeverMissTwiceActive: false,
                HasUpcomingScheduledBlockToday: false
            ),
        };

        var mixedDue = CoachNudgeEvaluator.DetermineDueNudges(
            userId,
            today,
            new TimeOnly(19, 5),
            prefs,
            mixed
        );
        Assert.HasCount(1, mixedDue);
        Assert.AreEqual("At-Risk Habits Today", mixedDue[0].Title);
        StringAssert.Contains(mixedDue[0].Body, "Hydrate 8 Cups");
        Assert.IsFalse(mixedDue[0].Body.Contains("Evening Stretch", StringComparison.Ordinal));

        // Before 19:00 without Never-Miss-Twice -> no general at-risk nudge yet
        var earlyDue = CoachNudgeEvaluator.DetermineDueNudges(
            userId,
            today,
            new TimeOnly(18, 30),
            prefs,
            mixed
        );
        Assert.IsEmpty(earlyDue);

        // Once the scheduled block has ended unlogged (HasUpcomingScheduledBlockToday == false), nudges trigger again
        var endedWithoutLog = scheduledOnly
            .Select(h => h with { HasUpcomingScheduledBlockToday = false })
            .ToList();
        var afterEndDue = CoachNudgeEvaluator.DetermineDueNudges(
            userId,
            today,
            new TimeOnly(22, 18),
            prefs,
            endedWithoutLog
        );
        Assert.HasCount(1, afterEndDue);
        StringAssert.Contains(afterEndDue[0].Title, "Evening Reading");
        StringAssert.Contains(afterEndDue[0].Title, "Never Miss Twice");
    }

    [TestMethod]
    public void IsWithinQuietHours_HandlesOvernightSameDayAndDisabledRanges()
    {
        // Overnight window 22:30 - 06:30
        Assert.IsTrue(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(23, 15), "22:30", "06:30")
        );
        Assert.IsTrue(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(5, 45), "22:30", "06:30")
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(14, 0), "22:30", "06:30")
        );

        // Same-day window 13:00 - 15:00
        Assert.IsTrue(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(13, 30), "13:00", "15:00")
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(15, 0), "13:00", "15:00")
        );

        // Disabled when null or blank
        Assert.IsFalse(CoachNudgeEvaluator.IsWithinQuietHours(new TimeOnly(23, 30), null, null));
    }

    [TestMethod]
    public void IsDueForMorningMotivation_RespectsScheduleWindowQuietHoursAndAiOptIn()
    {
        var today = new DateOnly(2026, 12, 28);
        var defaultPrefs = CreatePrefs(
            quietStart: "22:30",
            quietEnd: "06:30",
            aiEnabled: true,
            enableMorningMotivation: true,
            morningMotivationTimeLocal: "07:00"
        );

        // Before target time -> false
        Assert.IsFalse(
            CoachNudgeEvaluator.IsDueForMorningMotivation(today, new TimeOnly(6, 55), defaultPrefs)
        );

        // Inside 3-hour window outside quiet hours -> true
        Assert.IsTrue(
            CoachNudgeEvaluator.IsDueForMorningMotivation(today, new TimeOnly(7, 15), defaultPrefs)
        );
        Assert.IsTrue(
            CoachNudgeEvaluator.IsDueForMorningMotivation(today, new TimeOnly(9, 59), defaultPrefs)
        );

        // At or after +3h window end -> false
        Assert.IsFalse(
            CoachNudgeEvaluator.IsDueForMorningMotivation(today, new TimeOnly(10, 0), defaultPrefs)
        );

        // During quiet hours -> false
        var quietConflictPrefs = CreatePrefs(
            quietStart: "22:30",
            quietEnd: "08:00",
            morningMotivationTimeLocal: "07:00"
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsDueForMorningMotivation(
                today,
                new TimeOnly(7, 30),
                quietConflictPrefs
            )
        );

        // Disabled flags or already sent today -> false
        Assert.IsFalse(
            CoachNudgeEvaluator.IsDueForMorningMotivation(
                today,
                new TimeOnly(7, 30),
                CreatePrefs(aiEnabled: false)
            )
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsDueForMorningMotivation(
                today,
                new TimeOnly(7, 30),
                CreatePrefs(enableMorningMotivation: false)
            )
        );
        Assert.IsFalse(
            CoachNudgeEvaluator.IsDueForMorningMotivation(
                today,
                new TimeOnly(7, 30),
                CreatePrefs(lastMorningMotivationLocalDate: today)
            )
        );
    }
}
