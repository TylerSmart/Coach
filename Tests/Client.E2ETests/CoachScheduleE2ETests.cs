using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class CoachScheduleE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ProposeConfirmEditAndCalendarSettings_WorkEndToEndAndRenderCleanly()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        // 1. Create an auto-scheduled habit starting tomorrow/morning via Goals workspace
        await Page.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals");
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog
            .Locator("input[formcontrolname='title']")
            .FillAsync("Evening Deep Reading");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Schedule" }).ClickAsync();
        await habitDialog.Locator("input[formcontrolname='estimatedMinutes']").FillAsync("30");
        await habitDialog
            .Locator("mat-slide-toggle[formcontrolname='autoScheduleEnabled']")
            .ClickAsync();
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // 2. Navigate to Schedule Planner and switch to 7-Day view -> Propose Schedule
        await Page.Locator("nav.desktop-nav a[routerlink='/schedule']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Schedule");

        await Page.Locator("button.view-pill", new() { HasText = "7 Days" }).ClickAsync();
        await Page.GetByTestId("propose-schedule-btn").ClickAsync();

        await Expect(Page.GetByTestId("confirm-drafts-banner")).ToBeVisibleAsync();
        await Expect(Page.Locator("body")).ToContainTextAsync("Evening Deep Reading");
        await CaptureVisualQaAsync("01-schedule-drafts-desktop-light");

        // 3. Edit a proposed block via BlockEditDialog
        var firstBlock = Page.Locator(".timeline-item.is-coach-block").First;
        await firstBlock.Locator("button[aria-label='Edit block']").ClickAsync();
        var blockDialog = Page.Locator("app-block-edit-dialog");
        await Expect(blockDialog).ToBeVisibleAsync();
        await blockDialog
            .Locator("input[formcontrolname='title']")
            .FillAsync("Evening Deep Reading · Confirmed");
        await blockDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(blockDialog).Not.ToBeVisibleAsync();

        // 4. Confirm draft blocks
        await Page.GetByTestId("confirm-schedule-btn").ClickAsync();
        await Expect(Page.GetByTestId("confirm-drafts-banner")).ToHaveCountAsync(0);
        await Expect(Page.Locator("body")).ToContainTextAsync("Evening Deep Reading · Confirmed");
        await CaptureVisualQaAsync("02-schedule-confirmed-desktop-light");

        // 5. Visit /settings?tab=calendar and verify Google Calendar note + SSRF ICS validation + valid ICS feed
        await Page.GotoAsync($"{ServerUrl}/settings?tab=calendar");
        var calPanel = Page.Locator("app-calendar-settings-panel");
        await Expect(calPanel).ToBeVisibleAsync();
        await Expect(calPanel).ToContainTextAsync("Coach");

        await calPanel.Locator("input[formcontrolname='name']").FillAsync("SSRF Blocked");
        await calPanel
            .Locator("input[formcontrolname='url']")
            .FillAsync("http://127.0.0.1/cal.ics");
        await Page.GetByTestId("add-ics-feed-btn").ClickAsync();
        await Expect(Page.GetByTestId("ics-feed-error")).ToBeVisibleAsync();

        await calPanel.Locator("input[formcontrolname='name']").FillAsync("Work Calendar");
        await calPanel
            .Locator("input[formcontrolname='url']")
            .FillAsync("https://calendar.example.com/private/work.ics");
        await Page.GetByTestId("add-ics-feed-btn").ClickAsync();
        await Expect(Page.GetByTestId("ics-feed-row-Work Calendar")).ToBeVisibleAsync();
        await CaptureVisualQaAsync("03-calendar-settings-desktop-light");

        // 6. Verify Today Hub displays Today's Timeline if scheduled today, switch Dark & 360px Mobile
        await Page.Locator("nav.desktop-nav a[routerlink='/today']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Today");

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
        await Page.Locator("nav.desktop-nav a[routerlink='/schedule']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Schedule");
        await CaptureVisualQaAsync("04-schedule-desktop-dark");

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(mobileOverflow, "Schedule planner overflowed horizontally at 360x800.");
        await CaptureVisualQaAsync("05-schedule-mobile-360-dark");

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Light" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        await CaptureVisualQaAsync("06-schedule-mobile-360-light");
    }
}
