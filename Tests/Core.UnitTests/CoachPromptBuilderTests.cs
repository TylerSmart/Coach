using App.Core.Ai;
using App.Core.Coach;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class CoachPromptBuilderTests
{
    [TestMethod]
    public void BuildBaseSystemPrompt_IncludesPersonaGuidanceAndPersonalContextNote()
    {
        var prompt = CoachPromptBuilder.BuildBaseSystemPrompt(
            CoachPersonaPreset.AnalyticalDataDriven,
            "Shift worker Tue/Thu night, prefer concise numbers.",
            "Summarize this week."
        );

        StringAssert.Contains(prompt, "Analytical & Data-Driven");
        StringAssert.Contains(prompt, "Shift worker Tue/Thu night");
        StringAssert.Contains(prompt, "1-click user confirmation");
        StringAssert.Contains(prompt, "Never mention XP, badges, points, or confetti.");
        StringAssert.Contains(prompt, "Summarize this week.");
    }

    [TestMethod]
    public void StripMarkdownCodeFences_RemovesThinkBlocksAndJsonFences()
    {
        const string raw =
            "<think>reasoning about habit timing</think>\n```json\n{\"reply\":\"Stay steady.\"}\n```";

        var cleaned = CoachPromptBuilder.StripMarkdownCodeFences(raw);

        Assert.AreEqual("{\"reply\":\"Stay steady.\"}", cleaned);
    }

    [TestMethod]
    public void BuildFallbackGoalArchitectDraft_AndSosPepTalk_IncludeAnchors()
    {
        var draft = CoachPromptBuilder.BuildFallbackGoalArchitectDraft(
            "Run a steady 10K without burnout",
            lifeAreaId: null,
            localToday: new DateOnly(2026, 12, 22)
        );

        Assert.IsTrue(draft.UsedFallback);
        Assert.IsNotEmpty(draft.Milestones);
        Assert.IsNotEmpty(draft.Habits);
        Assert.IsFalse(string.IsNullOrWhiteSpace(draft.Habits[0].MinimumViableTitle));

        var sos = CoachPromptBuilder.BuildFallbackSosPepTalk(
            CoachPersonaPreset.DirectToughLove,
            "Evening Reading",
            "Protect sleep quality",
            "If tired, read 2 pages only",
            "Feeling drained"
        );

        Assert.IsTrue(sos.UsedFallback);
        StringAssert.Contains(sos.Message, "Evening Reading");
        Assert.IsTrue(
            sos.ActionSteps.Any(s => s.Contains("Protect sleep quality", StringComparison.Ordinal))
        );
        Assert.IsTrue(sos.ActionSteps.Any(s => s.Contains("2 pages", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void BuildFallbackGoalArchitectDraft_ParsesRelativeMonthsDistillsTitleAndSetsSundayReview()
    {
        var today = new DateOnly(2026, 6, 1);
        var draft = CoachPromptBuilder.BuildFallbackGoalArchitectDraft(
            "I want to build a clean TypeScript CLI tool in 3 months",
            lifeAreaId: null,
            localToday: today
        );

        Assert.AreEqual(today.AddDays(90), draft.SuggestedTargetDate);
        Assert.IsFalse(draft.GoalTitle.Contains("I want to", StringComparison.OrdinalIgnoreCase));
        Assert.HasCount(2, draft.Habits);
        Assert.AreEqual(CoachWeekdayMask.Sunday, draft.Habits[1].WeekdaysMask);
        Assert.IsTrue(draft.Habits[0].AutoScheduleEnabled);
    }
}
