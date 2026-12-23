using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class CoachAiE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task CoachAiWorkflowsAndAdminLlmSettings_WorkEndToEndAndRenderCleanly()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        // 1. Seed a habit on Today Hub and generate Morning Coach Briefing + SOS Pep Talk
        await Page.GetByTestId("new-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Deep Work Anchor");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button", new() { HasText = "Coach Briefing" }).First.ClickAsync();
        await Expect(Page.GetByTestId("morning-ai-briefing")).ToBeVisibleAsync();

        // SOS Pep Talk fallback check
        await Page.GetByTestId("today-sos-btn").ClickAsync();
        var sosDialog = Page.Locator("app-sos-rescue-dialog");
        await Expect(sosDialog).ToBeVisibleAsync();
        await sosDialog.GetByTestId("sos-pep-talk-btn").ClickAsync();
        await Expect(sosDialog.GetByTestId("sos-pep-talk-msg")).ToBeVisibleAsync();
        await Page.WaitForTimeoutAsync(200);
        await CaptureVisualQaAsync("01-sos-pep-talk-desktop-light", fullPage: false);
        await sosDialog.Locator("button[aria-label='Close SOS rescue']").ClickAsync();
        await Expect(sosDialog).Not.ToBeVisibleAsync();

        // 2. Navigate to /coach -> Coach Chat (deterministic fallback with 1-click proposal trigger)
        await Page.Locator("nav.desktop-nav a[routerlink='/coach']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Coach AI");

        await Page.GetByTestId("coach-chat-input")
            .FillAsync("Having a hard week keeping my Deep Work Anchor going");
        await Page.GetByTestId("coach-chat-send-btn").ClickAsync();
        await Expect(Page.GetByTestId("coach-chat-messages")).ToContainTextAsync("Coach");
        await CaptureVisualQaAsync("02-coach-chat-desktop-light");

        // 3. Weekly Briefs tab -> Generate Weekly Brief & Accept 1-click proposal
        await Page.Locator(".mat-mdc-tab", new() { HasText = "Weekly Briefs" }).ClickAsync();
        await Page.GetByTestId("generate-weekly-brief-btn").ClickAsync();
        await Expect(Page.Locator("app-weekly-briefs")).ToContainTextAsync("Highlights");
        var acceptBtn = Page.Locator(
            "app-weekly-briefs button",
            new() { HasText = "Accept" }
        ).First;
        if (await acceptBtn.CountAsync() > 0)
        {
            await acceptBtn.ClickAsync();
            await Expect(Page.Locator("app-weekly-briefs")).ToContainTextAsync("Accepted");
        }
        await CaptureVisualQaAsync("03-weekly-briefs-desktop-light");

        // 4. Goal Architect tab -> Prompt -> Review-before-Save -> Save to Goals & Habits
        await Page.Locator(".mat-mdc-tab", new() { HasText = "Goal Architect" }).ClickAsync();
        await Page.GetByTestId("architect-prompt-input")
            .FillAsync("Build a consistent 10K training base");
        await Page.GetByTestId("run-architect-btn").ClickAsync();
        await Expect(Page.GetByTestId("architect-review-editor")).ToBeVisibleAsync();
        await CaptureVisualQaAsync("04-goal-architect-desktop-light");

        await Page.GetByTestId("save-architect-plan-btn").ClickAsync();
        await Expect(Page.GetByTestId("architect-open-goals-link")).ToBeVisibleAsync();

        await Page.GetByTestId("architect-open-goals-link").ClickAsync();
        await Expect(Page.Locator("body"))
            .ToContainTextAsync("Build a consistent 10K training base");

        // 5. Visit /settings?tab=llm (first user is Admin in test environment) and configure Local LLM
        await Page.GotoAsync($"{ServerUrl}/settings?tab=llm");
        var llmPanel = Page.GetByTestId("admin-llm-panel");
        await Expect(llmPanel).ToBeVisibleAsync();
        await llmPanel.GetByTestId("llm-conn-name").FillAsync("Studio Ollama");
        await llmPanel.GetByTestId("llm-conn-url").FillAsync("http://192.168.1.50:11434");
        await llmPanel.GetByTestId("add-llm-conn-btn").ClickAsync();
        await Expect(Page.GetByTestId("llm-conn-row-Studio Ollama")).ToBeVisibleAsync();

        await llmPanel.GetByTestId("llm-model-name").FillAsync("qwen2.5:14b");
        await llmPanel.GetByTestId("add-llm-model-btn").ClickAsync();
        await Expect(llmPanel).ToContainTextAsync("qwen2.5:14b");

        await llmPanel.GetByTestId("llm-profile-name").FillAsync("Deep Reasoning");
        await llmPanel.GetByTestId("add-llm-profile-btn").ClickAsync();
        await Expect(llmPanel).ToContainTextAsync("Deep Reasoning");
        await CaptureVisualQaAsync("05-admin-llm-settings-desktop-light");

        // 6. Verify Dark mode & 360px Mobile zero-overflow on /coach
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
        await Page.Locator("nav.desktop-nav a[routerlink='/coach']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Coach AI");
        await CaptureVisualQaAsync("06-coach-chat-desktop-dark");

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            @"() => document.documentElement.scrollWidth > window.innerWidth + 1 ||
                    Array.from(document.querySelectorAll('app-coach-chat .sessions-pane, app-coach-chat .thread-pane')).some(el => el.getBoundingClientRect().right > window.innerWidth + 1)"
        );
        Assert.IsFalse(mobileOverflow, "Coach AI page overflowed horizontally at 360x800.");
        await CaptureVisualQaAsync("07-coach-chat-mobile-360-dark");

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Light" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        await CaptureVisualQaAsync("08-coach-chat-mobile-360-light");
    }
}
