using System.Globalization;
using App.Core.Coach;
using App.Core.Notifications;

namespace App.Core.Analytics;

public sealed record HabitNudgeCandidate(
    Guid HabitId,
    string Title,
    bool IsMutedForPush,
    bool IsScheduledToday,
    bool HasLoggedToday,
    bool IsNeverMissTwiceActive,
    bool HasUpcomingScheduledBlockToday = false
);

public sealed record DueCoachNudge(
    NotificationType Type,
    string Title,
    string Body,
    string ActionUrl,
    string DeduplicationKey
);

public static class CoachNudgeEvaluator
{
    public static bool IsWithinQuietHours(
        TimeOnly localTime,
        string? quietStartLocal,
        string? quietEndLocal
    )
    {
        if (
            string.IsNullOrWhiteSpace(quietStartLocal)
            || string.IsNullOrWhiteSpace(quietEndLocal)
            || !TimeOnly.TryParseExact(
                quietStartLocal.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var start
            )
            || !TimeOnly.TryParseExact(
                quietEndLocal.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var end
            )
        )
        {
            return false;
        }

        if (start == end)
        {
            return false;
        }

        // Overnight range (e.g. 22:30 -> 06:30)
        if (start > end)
        {
            return localTime >= start || localTime < end;
        }

        // Same-day range (e.g. 13:00 -> 15:00)
        return localTime >= start && localTime < end;
    }

    public static IReadOnlyList<DueCoachNudge> DetermineDueNudges(
        Guid userId,
        DateOnly localDate,
        TimeOnly localTime,
        UserCoachPreferencesDto prefs,
        bool hasMorningCheckInToday,
        bool hasEveningCheckInToday,
        IReadOnlyList<HabitNudgeCandidate> habits
    )
    {
        ArgumentNullException.ThrowIfNull(prefs);
        ArgumentNullException.ThrowIfNull(habits);

        if (IsWithinQuietHours(localTime, prefs.QuietHoursStartLocal, prefs.QuietHoursEndLocal))
        {
            return [];
        }

        var due = new List<DueCoachNudge>();

        if (
            prefs.EnableMorningPush
            && !hasMorningCheckInToday
            && TryParseHm(prefs.MorningRitualTimeLocal, out var morningTime)
            && IsWithinWindow(localTime, morningTime, windowMinutes: 45)
        )
        {
            due.Add(
                new DueCoachNudge(
                    Type: NotificationType.General,
                    Title: "Morning Coach Plan",
                    Body: "Take 60 seconds to set your intention and check your calendar blocks.",
                    ActionUrl: "/today",
                    DeduplicationKey: $"coach-morning-{userId:N}-{localDate:yyyyMMdd}"
                )
            );
        }

        if (
            prefs.EnableEveningPush
            && !hasEveningCheckInToday
            && TryParseHm(prefs.EveningRitualTimeLocal, out var eveningTime)
            && IsWithinWindow(localTime, eveningTime, windowMinutes: 45)
        )
        {
            due.Add(
                new DueCoachNudge(
                    Type: NotificationType.General,
                    Title: "Evening Reflection Check-In",
                    Body: "Close out today calmly, log any Minimum Viable wins, and note friction.",
                    ActionUrl: "/today",
                    DeduplicationKey: $"coach-evening-{userId:N}-{localDate:yyyyMMdd}"
                )
            );
        }

        if (prefs.EnableAtRiskNudgePush && localTime >= new TimeOnly(17, 0))
        {
            var eligibleAtRisk = habits
                .Where(h =>
                    !h.IsMutedForPush
                    && h.IsScheduledToday
                    && !h.HasLoggedToday
                    && !h.HasUpcomingScheduledBlockToday
                )
                .ToList();

            var neverMissTwiceItems = eligibleAtRisk.Where(h => h.IsNeverMissTwiceActive).ToList();

            if (neverMissTwiceItems.Count > 0)
            {
                var first = neverMissTwiceItems[0];
                due.Add(
                    new DueCoachNudge(
                        Type: NotificationType.TaskActivity,
                        Title: $"Protect '{first.Title}' — Never Miss Twice",
                        Body: "One 2-minute Minimum Viable rep keeps your habit chain alive today.",
                        ActionUrl: "/today",
                        DeduplicationKey: $"coach-nmt-{userId:N}-{localDate:yyyyMMdd}"
                    )
                );
            }
            else if (
                eligibleAtRisk.Count > 0
                && TryParseHm(prefs.EveningRitualTimeLocal, out var eveTime)
                && localTime >= eveTime.AddMinutes(-90)
                && localTime <= eveTime.AddMinutes(45)
            )
            {
                var names = string.Join(", ", eligibleAtRisk.Take(2).Select(h => h.Title));
                due.Add(
                    new DueCoachNudge(
                        Type: NotificationType.TaskActivity,
                        Title: "At-Risk Habits Today",
                        Body: $"{eligibleAtRisk.Count} due habit(s) left ({names}) — shrink to Minimum Viable if pressed for time.",
                        ActionUrl: "/today",
                        DeduplicationKey: $"coach-atrisk-{userId:N}-{localDate:yyyyMMdd}"
                    )
                );
            }
        }

        return due;
    }

    private static bool TryParseHm(string? raw, out TimeOnly time) =>
        TimeOnly.TryParseExact(
            raw?.Trim(),
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out time
        );

    private static bool IsWithinWindow(TimeOnly current, TimeOnly target, int windowMinutes)
    {
        var diff = (current.ToTimeSpan() - target.ToTimeSpan()).TotalMinutes;
        return diff >= 0 && diff <= windowMinutes;
    }
}
