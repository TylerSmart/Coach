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

        // 1. Seed a habit via Goals workspace and test SOS Pep Talk on Today Hub
        await CreateHabitViaGoalsAsync("Deep Work Anchor");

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

        // Connections tab
        await llmPanel.Locator(".mat-mdc-tab", new() { HasText = "Connections" }).ClickAsync();
        await llmPanel.GetByTestId("add-connection-btn").ClickAsync();
        var connDialog = Page.GetByTestId("connection-editor-form");
        await Expect(connDialog).ToBeVisibleAsync();
        await connDialog.GetByTestId("connection-form-name").FillAsync("Studio Ollama");
        await connDialog
            .GetByTestId("connection-form-base-url")
            .FillAsync("http://192.168.1.50:11434");
        await connDialog.GetByTestId("save-connection-btn").ClickAsync();
        await Expect(connDialog).Not.ToBeVisibleAsync();
        await Expect(llmPanel.GetByTestId("connection-cards-list"))
            .ToContainTextAsync("Studio Ollama");

        // Models tab
        await llmPanel.Locator(".mat-mdc-tab", new() { HasText = "Models" }).ClickAsync();
        await llmPanel.GetByTestId("add-model-config-btn").ClickAsync();
        var modelDialog = Page.GetByTestId("model-config-editor-form");
        await Expect(modelDialog).ToBeVisibleAsync();
        await modelDialog.GetByTestId("model-config-model").FillAsync("qwen2.5:14b");
        await modelDialog.GetByTestId("save-model-config-btn").ClickAsync();
        await Expect(modelDialog).Not.ToBeVisibleAsync();
        await Expect(llmPanel.GetByTestId("model-config-cards-list"))
            .ToContainTextAsync("qwen2.5:14b");

        // Profiles tab
        await llmPanel.Locator(".mat-mdc-tab", new() { HasText = "Profiles" }).ClickAsync();
        await llmPanel.GetByTestId("add-profile-btn").ClickAsync();
        var profileDialog = Page.GetByTestId("profile-editor-form");
        await Expect(profileDialog).ToBeVisibleAsync();
        await profileDialog.GetByTestId("profile-form-name").FillAsync("Deep Reasoning");
        await profileDialog.GetByTestId("save-profile-btn").ClickAsync();
        await Expect(profileDialog).Not.ToBeVisibleAsync();
        await Expect(llmPanel.GetByTestId("profile-cards-list"))
            .ToContainTextAsync("Deep Reasoning");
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

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task GoalArchitectRecurrence_ChatStarterChips_AndBriefsDeepLinkWork()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        // Deep-link query param ?tab=briefs selects Weekly Briefs tab
        await Page.GotoAsync($"{ServerUrl}/coach?tab=briefs");
        await Expect(Page.Locator("app-weekly-briefs")).ToBeVisibleAsync();

        // Chat tab renders starter prompt chips when thread is empty
        await Page.GotoAsync($"{ServerUrl}/coach");
        var starterChips = Page.GetByTestId("chat-starter-chip");
        await Expect(starterChips.First).ToBeVisibleAsync();
        await starterChips.First.ClickAsync();
        await Expect(Page.Locator("app-coach-chat")).ToContainTextAsync("offline fallback");

        // Goal Architect tab embeds RecurrencePicker inside editable draft habits
        await Page.Locator(".mat-mdc-tab", new() { HasText = "Goal Architect" }).ClickAsync();
        await Page.GetByTestId("architect-prompt-input").FillAsync("Write clean docs in 3 months");
        await Page.GetByTestId("run-architect-btn").ClickAsync();
        var review = Page.GetByTestId("architect-review-editor");
        await Expect(review).ToBeVisibleAsync();
        await Expect(review.Locator("app-recurrence-picker").First).ToBeVisibleAsync();
    }
}
