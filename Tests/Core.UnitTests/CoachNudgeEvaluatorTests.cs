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
        bool enableMorning = true,
        bool enableEvening = true,
        bool enableAtRisk = true
    ) =>
        new(
            TimeZoneId: "America/Denver",
            ActiveDayStartLocal: "07:00",
            ActiveDayEndLocal: "22:00",
            QuietHoursStartLocal: quietStart,
            QuietHoursEndLocal: quietEnd,
            EnergyPeakWindow: EnergyPeakWindow.Morning,
            AiEnabled: true,
            PersonaPreset: CoachPersonaPreset.SupportivePragmatic,
            PersonalContextNote: null,
            MorningRitualTimeLocal: "07:30",
            EveningRitualTimeLocal: "20:30",
            EnableMorningPush: enableMorning,
            EnableEveningPush: enableEvening,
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
            LastAutoProposedAtUtc: null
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
            false,
            false,
            habits
        );
        Assert.IsEmpty(suppressed);

        // Outside quiet hours: muted habit skipped, unmuted Never-Miss-Twice + Evening push fire
        var due = CoachNudgeEvaluator.DetermineDueNudges(
            userId,
            today,
            new TimeOnly(20, 40),
            CreatePrefs("22:30", "06:30"),
            hasMorningCheckInToday: true,
            hasEveningCheckInToday: false,
            habits
        );

        Assert.HasCount(2, due);
        Assert.IsTrue(
            due.Any(d => d.Title.Contains("Evening Reflection", StringComparison.Ordinal))
        );
        Assert.IsTrue(due.Any(d => d.Title.Contains("Active Reading", StringComparison.Ordinal)));
        Assert.IsFalse(due.Any(d => d.Title.Contains("Muted", StringComparison.Ordinal)));
    }
}
