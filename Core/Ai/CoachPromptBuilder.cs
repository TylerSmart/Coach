using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
        var title = cleanPrompt.Length > 80 ? $"{cleanPrompt[..77]}..." : cleanPrompt;
        return new GoalArchitectDraftDto(
            GoalTitle: string.IsNullOrWhiteSpace(title) ? "Consistent Progress Plan" : title,
            Description: $"Structured starter plan generated for: {cleanPrompt}",
            WhyStatement: "Protect steady momentum with small, repeatable sessions.",
            SuggestedTargetDate: localToday.AddDays(60),
            LifeAreaId: lifeAreaId,
            Milestones:
            [
                new GoalArchitectDraftMilestoneDto("Baseline week established (3+ reps)", 14),
                new GoalArchitectDraftMilestoneDto("Midpoint consistency checkpoint", 35),
                new GoalArchitectDraftMilestoneDto("Target goal milestone review", 60),
            ],
            Habits:
            [
                new GoalArchitectDraftHabitDto(
                    Title: title.Length > 0 ? $"Core Practice: {title}" : "Core Daily Practice",
                    Kind: HabitKind.Build,
                    CadenceType: HabitCadenceType.TimesPerWeek,
                    TimesPerWeekTarget: 4,
                    TargetValue: null,
                    TargetUnit: null,
                    MinimumViableTitle: "5-minute starter rep",
                    CueText: "After finishing morning routine",
                    IfThenPlan: "If my day gets overloaded, then I will shrink to the 5-minute Minimum Viable rep instead of skipping.",
                    WhyStatement: "Stay connected to the goal without burning out.",
                    EstimatedMinutes: 25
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
                    EstimatedMinutes: 10
                ),
            ],
            UsedFallback: true,
            Notice: notice
                ?? "Generated with deterministic Coach scaffolding (review and adjust every item before saving)."
        );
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

    public static RitualBriefingResponseDto BuildFallbackRitualBriefing(
        string period,
        CoachPersonaPreset preset,
        int dueTodayCount,
        int neverMissTwiceCount,
        int conflictCount,
        int dueMilestoneCount
    )
    {
        var isEvening = string.Equals(period, "Evening", StringComparison.OrdinalIgnoreCase);
        var normalizedPeriod = isEvening ? "Evening" : "Morning";
        var prompts = new List<string>();

        if (isEvening)
        {
            var summary = preset switch
            {
                CoachPersonaPreset.AnalyticalDataDriven =>
                    $"Evening close-out: {dueTodayCount} scheduled item(s), {neverMissTwiceCount} Never-Miss-Twice priority item(s), {conflictCount} schedule conflict(s).",
                CoachPersonaPreset.DirectToughLove =>
                    "Close the loop cleanly tonight. Honest slips teach us where timing or friction broke down; unfinished items can be Minimum Viable'd before sleep.",
                _ =>
                    "Take two minutes to wrap up today honestly. Note what felt smooth, tag any friction without self-criticism, and protect sleep.",
            };

            prompts.Add("Did any friction tag repeat today (TooTired, CalendarConflict, Forgot)?");
            prompts.Add("Can one unfinished habit take a 2-minute Minimum Viable rep right now?");
            if (dueMilestoneCount > 0)
            {
                prompts.Add(
                    $"{dueMilestoneCount} goal milestone(s) are due — review tomorrow's first step."
                );
            }
            return new RitualBriefingResponseDto(
                normalizedPeriod,
                summary,
                prompts,
                UsedFallback: true
            );
        }
        else
        {
            var summary = preset switch
            {
                CoachPersonaPreset.AnalyticalDataDriven =>
                    $"Morning plan: {dueTodayCount} habit(s) scheduled, {neverMissTwiceCount} Never-Miss-Twice recovery target(s), {conflictCount} calendar conflict(s).",
                CoachPersonaPreset.DirectToughLove => neverMissTwiceCount > 0
                    ? $"Priority #1 today: protect your {neverMissTwiceCount} Never-Miss-Twice recovery habit(s) first before your calendar fills up."
                    : $"Lock in your top anchor block for {dueTodayCount} scheduled habit(s) while willpower is high.",
                _ => neverMissTwiceCount > 0
                    ? $"Start gentle and protective today: shrinking {neverMissTwiceCount} Never-Miss-Twice habit(s) to Minimum Viable keeps the streak intact."
                    : $"Focus on steady flow across {dueTodayCount} due habit(s) today — start with your clearest routine cue.",
            };

            prompts.Add(
                neverMissTwiceCount > 0
                    ? $"Protect your {neverMissTwiceCount} Never-Miss-Twice item(s) early."
                    : "Anchor your primary habit right after an existing morning cue."
            );
            if (conflictCount > 0)
            {
                prompts.Add(
                    $"Resolve {conflictCount} calendar conflict(s) in Schedule before midday."
                );
            }
            if (dueMilestoneCount > 0)
            {
                prompts.Add(
                    $"Advance 1 step toward your {dueMilestoneCount} due goal milestone(s)."
                );
            }
            return new RitualBriefingResponseDto(
                normalizedPeriod,
                summary,
                prompts,
                UsedFallback: true
            );
        }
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
