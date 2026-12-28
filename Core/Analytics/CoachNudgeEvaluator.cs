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
            else if (eligibleAtRisk.Count > 0 && localTime >= new TimeOnly(19, 0))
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

    public static bool IsDueForMorningMotivation(
        DateOnly localDate,
        TimeOnly localTime,
        UserCoachPreferencesDto prefs
    )
    {
        ArgumentNullException.ThrowIfNull(prefs);

        if (
            !prefs.EnableMorningMotivationPush
            || !prefs.AiEnabled
            || prefs.LastMorningMotivationLocalDate == localDate
        )
        {
            return false;
        }

        if (IsWithinQuietHours(localTime, prefs.QuietHoursStartLocal, prefs.QuietHoursEndLocal))
        {
            return false;
        }

        var start = TimeOnly.TryParseExact(
            prefs.MorningMotivationTimeLocal?.Trim(),
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsedStart
        )
            ? parsedStart
            : new TimeOnly(7, 0);

        var windowEnd = start.Hour <= 20 ? start.AddHours(3) : new TimeOnly(23, 59, 59);
        return localTime >= start && localTime < windowEnd;
    }
}
