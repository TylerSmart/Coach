using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using App.Core.Coach;

namespace App.Core.Ai;

public static class CoachPromptBuilder
{
    public static string GetPersonaGuidance(CoachPersonaPreset preset) =>
        preset switch
        {
            CoachPersonaPreset.SupportivePragmatic =>
                "Tone: Supportive & Pragmatic. Calm, grounded, practical, zero guilt-tripping, zero gamification hype, always offering a concrete Minimum Viable step.",
            CoachPersonaPreset.DirectToughLove =>
                "Tone: Direct & Tough-Love. Candid, concise, respects the user's agency, calls out rationalization directly without being cruel, focuses on action.",
            CoachPersonaPreset.AnalyticalDataDriven =>
                "Tone: Analytical & Data-Driven. Lead with completion percentages, Habit Strength trajectories, friction tag counts, energy correlations, and timing patterns.",
            CoachPersonaPreset.WarmAccountability =>
                "Tone: Warm Accountability Partner. Encouraging, conversational, validates effort on tough days while keeping commitments visible.",
            _ => "Tone: Supportive & Pragmatic.",
        };

    public static string BuildBaseSystemPrompt(
        CoachPersonaPreset preset,
        string? personalContextNote,
        string taskInstructions
    )
    {
        var sb = new StringBuilder();
        sb.AppendLine(
            "You are Coach, a private habit & goal coach integrated into a calm scheduling app."
        );
        sb.AppendLine(GetPersonaGuidance(preset));
        if (!string.IsNullOrWhiteSpace(personalContextNote))
        {
            sb.AppendLine();
            sb.AppendLine("User's personal context note (honor all constraints below):");
            sb.AppendLine(personalContextNote.Trim());
        }

        sb.AppendLine();
        sb.AppendLine(
            "Strict honesty & safety rules: ONLY reference facts present in the supplied JSON context. "
                + "Never claim you already edited, deleted, completed, or rescheduled any habit, goal, or calendar block — "
                + "all changes MUST be returned as structured proposals for explicit 1-click user confirmation. "
                + "Never mention XP, badges, points, or confetti."
        );
        sb.AppendLine();
        sb.AppendLine(taskInstructions);
        return sb.ToString().Trim();
    }

    public static string StripMarkdownCodeFences(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();

        // Remove leading <think>...</think> if a reasoning model emitted it inline.
        var thinkEnd = trimmed.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (thinkEnd >= 0 && trimmed.Contains("<think>", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[(thinkEnd + "</think>".Length)..].Trim();
        }

        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }
            else
            {
                trimmed = trimmed[3..];
            }

            var closingIdx = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (closingIdx >= 0)
            {
                trimmed = trimmed[..closingIdx];
            }
        }

        return trimmed.Trim();
    }

    public static GoalArchitectDraftDto BuildFallbackGoalArchitectDraft(
        string prompt,
        Guid? lifeAreaId,
        DateOnly localToday,
        string? notice = null
    )
    {
        var cleanPrompt = prompt.Trim();
        var goalTitle = DistillGoalTitle(cleanPrompt);
        var practiceTitle = DistillPracticeTitle(cleanPrompt);
        var targetDays = ParseGoalTimeframeDays(cleanPrompt, localToday);
        var m1Days = Math.Max(7, (int)Math.Round(targetDays * 0.25));
        var m2Days = Math.Max(m1Days + 7, (int)Math.Round(targetDays * 0.6));
        if (m2Days >= targetDays)
        {
            m2Days = Math.Max(m1Days + 1, targetDays - 5);
        }

        return new GoalArchitectDraftDto(
            GoalTitle: string.IsNullOrWhiteSpace(goalTitle)
                ? "Consistent Progress Plan"
                : goalTitle,
            Description: $"Structured starter plan generated for: {cleanPrompt}",
            WhyStatement: "Protect steady momentum with small, repeatable sessions.",
            SuggestedTargetDate: localToday.AddDays(targetDays),
            LifeAreaId: lifeAreaId,
            Milestones:
            [
                new GoalArchitectDraftMilestoneDto("Baseline week established (3+ reps)", m1Days),
                new GoalArchitectDraftMilestoneDto("Midpoint consistency checkpoint", m2Days),
                new GoalArchitectDraftMilestoneDto("Target goal milestone review", targetDays),
            ],
            Habits:
            [
                new GoalArchitectDraftHabitDto(
                    Title: string.IsNullOrWhiteSpace(practiceTitle)
                        ? "Core Daily Practice"
                        : $"Core Practice: {practiceTitle}",
                    Kind: HabitKind.Build,
                    CadenceType: HabitCadenceType.TimesPerWeek,
                    TimesPerWeekTarget: 4,
                    TargetValue: null,
                    TargetUnit: null,
                    MinimumViableTitle: "5-minute starter rep",
                    CueText: "After finishing morning routine",
                    IfThenPlan: "If my day gets overloaded, then I will shrink to the 5-minute Minimum Viable rep instead of skipping.",
                    WhyStatement: "Stay connected to the goal without burning out.",
                    EstimatedMinutes: 25,
                    WeekdaysMask: CoachWeekdayMask.AllDays,
                    AutoScheduleEnabled: true
                ),
                new GoalArchitectDraftHabitDto(
                    Title: "Weekly 10-minute progress review",
                    Kind: HabitKind.Build,
                    CadenceType: HabitCadenceType.SpecificWeekdays,
                    TimesPerWeekTarget: null,
                    TargetValue: null,
                    TargetUnit: null,
                    MinimumViableTitle: "2-minute calendar & next-step check",
                    CueText: "Sunday afternoon tea/coffee",
                    IfThenPlan: "If I miss Sunday, then I review first thing Monday morning.",
                    WhyStatement: "Adjust friction before it compounds.",
                    EstimatedMinutes: 10,
                    WeekdaysMask: CoachWeekdayMask.Sunday,
                    AutoScheduleEnabled: true
                ),
            ],
            UsedFallback: true,
            Notice: notice
                ?? "Generated with deterministic Coach scaffolding (review and adjust every item before saving)."
        );
    }

    public static int ParseGoalTimeframeDays(string prompt, DateOnly localToday)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return 60;
        }

        var relativeMatch = Regex.Match(
            prompt,
            @"\b(?:in|within|over)\s+(\d{1,3})\s+(days?|weeks?|months?|years?)\b",
            RegexOptions.IgnoreCase
        );
        if (relativeMatch.Success && int.TryParse(relativeMatch.Groups[1].Value, out var amount))
        {
            var unit = relativeMatch.Groups[2].Value.ToLowerInvariant();
            var rawDays =
                unit.StartsWith("day", StringComparison.Ordinal) ? amount
                : unit.StartsWith("week", StringComparison.Ordinal) ? amount * 7
                : unit.StartsWith("month", StringComparison.Ordinal) ? amount * 30
                : amount * 365;
            return Math.Clamp(rawDays, 7, 730);
        }

        var byMonthMatch = Regex.Match(
            prompt,
            @"\bby\s+(jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|jun(?:e)?|jul(?:y)?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)(?:\s+(\d{1,2}))?\b",
            RegexOptions.IgnoreCase
        );
        if (byMonthMatch.Success)
        {
            var month = ParseMonthNumber(byMonthMatch.Groups[1].Value);
            if (month is >= 1 and <= 12)
            {
                var year = localToday.Year;
                var maxDay = DateTime.DaysInMonth(year, month);
                var day =
                    byMonthMatch.Groups[2].Success
                    && int.TryParse(byMonthMatch.Groups[2].Value, out var parsedDay)
                        ? Math.Clamp(parsedDay, 1, maxDay)
                        : Math.Min(15, maxDay);
                var candidate = new DateOnly(year, month, day);
                if (candidate <= localToday.AddDays(6))
                {
                    var nextYear = year + 1;
                    var nextMaxDay = DateTime.DaysInMonth(nextYear, month);
                    candidate = new DateOnly(nextYear, month, Math.Min(day, nextMaxDay));
                }

                return Math.Clamp(candidate.DayNumber - localToday.DayNumber, 7, 730);
            }
        }

        return 60;
    }

    private static int ParseMonthNumber(string token) =>
        token.Trim().ToLowerInvariant()[..3] switch
        {
            "jan" => 1,
            "feb" => 2,
            "mar" => 3,
            "apr" => 4,
            "may" => 5,
            "jun" => 6,
            "jul" => 7,
            "aug" => 8,
            "sep" => 9,
            "oct" => 10,
            "nov" => 11,
            "dec" => 12,
            _ => 0,
        };

    private static string DistillGoalTitle(string cleanPrompt)
    {
        if (string.IsNullOrWhiteSpace(cleanPrompt))
        {
            return string.Empty;
        }

        var normalized = Regex.Replace(cleanPrompt, @"\s+", " ").Trim();
        var stripped = Regex
            .Replace(
                normalized,
                @"^(?:i\s+(?:want|would\s+like|need|plan|hope)\s+to|help\s+me(?:\s+to)?|build\s+a\s+plan\s+(?:to|for)|goal:\s*)\s+",
                string.Empty,
                RegexOptions.IgnoreCase
            )
            .Trim();
        var baseText = stripped.Length >= 4 ? stripped : normalized;
        var capitalized =
            char.IsLetter(baseText[0]) && char.IsLower(baseText[0])
                ? char.ToUpper(baseText[0], CultureInfo.InvariantCulture) + baseText[1..]
                : baseText;

        return capitalized.Length <= 72 ? capitalized : $"{capitalized[..69].TrimEnd()}...";
    }

    private static string DistillPracticeTitle(string cleanPrompt)
    {
        if (string.IsNullOrWhiteSpace(cleanPrompt))
        {
            return string.Empty;
        }

        var normalized = DistillGoalTitle(cleanPrompt);
        var stripped = Regex
            .Split(
                normalized,
                @"\s+(?:while|without|so that|by\s+(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)|in\s+\d+\s+(?:day|week|month|year))",
                RegexOptions.IgnoreCase
            )[0]
            .Trim()
            .TrimEnd(',', ';', '.');

        var baseText = stripped.Length >= 6 ? stripped : normalized;
        var capitalized =
            char.IsLetter(baseText[0]) && char.IsLower(baseText[0])
                ? char.ToUpper(baseText[0], CultureInfo.InvariantCulture) + baseText[1..]
                : baseText;

        return capitalized.Length <= 52 ? capitalized : $"{capitalized[..49].TrimEnd()}...";
    }

    public static SosPepTalkResponseDto BuildFallbackSosPepTalk(
        CoachPersonaPreset preset,
        string? habitTitle,
        string? whyStatement,
        string? ifThenPlan,
        string? urgeNote
    )
    {
        var subject = string.IsNullOrWhiteSpace(habitTitle) ? "this commitment" : habitTitle;
        var opener = preset switch
        {
            CoachPersonaPreset.DirectToughLove =>
                $"An urge around {subject} is just temporary noise — it peaks and fades whether you act on it or not. Wait it out for 10 minutes before deciding anything.",
            CoachPersonaPreset.AnalyticalDataDriven =>
                $"Urge intensity typically subsides within 10–15 minutes of delay. Protecting your next checkpoint for {subject} preserves momentum.",
            CoachPersonaPreset.WarmAccountability =>
                $"Take a slow breath — feeling a pull around {subject} on a tough day is completely normal, and pausing right here already counts as a win.",
            _ =>
                $"Pause for two quiet breaths before acting on {subject}. You only need to navigate the next 10 minutes cleanly.",
        };

        var steps = new List<string>
        {
            "1. Step away from the immediate trigger environment and take 60 seconds to change room or posture.",
        };

        if (!string.IsNullOrWhiteSpace(whyStatement))
        {
            steps.Add($"2. Remember your personal why: \"{whyStatement.Trim()}\"");
        }
        else
        {
            steps.Add("2. Drink a full glass of water and wait 10 minutes on the Focus Timer.");
        }

        if (!string.IsNullOrWhiteSpace(ifThenPlan))
        {
            steps.Add($"3. Run your If-Then rescue plan: {ifThenPlan.Trim()}");
        }
        else
        {
            steps.Add(
                "3. Switch to your Minimum Viable action — keeping the thread alive beats perfection."
            );
        }

        if (!string.IsNullOrWhiteSpace(urgeNote))
        {
            steps.Add(
                $"Note acknowledged: \"{urgeNote.Trim()}\" — treat friction as data, not failure."
            );
        }

        return new SosPepTalkResponseDto(opener, steps, UsedFallback: true);
    }

    public static string SerializeProposalPayload(CoachProposalPayload payload) =>
        JsonSerializer.Serialize(
            payload,
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            }
        );
}
