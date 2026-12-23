using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class CoachAnalyticsE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AnalyticsDashboard_RendersChartsExportsAndFullAppPassesComprehensiveVisualQa()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        // 1. Seed a habit + log a Full completion on Today Hub so Analytics has rich live signals
        await Page.GetByTestId("new-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Morning Mobility");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        await Page.Locator("app-habit-check-in-card button", new() { HasText = "Done" })
            .First.ClickAsync();
        await Page.WaitForTimeoutAsync(250);

        // 2. Navigate to /analytics and verify KPIs, 1-year Heatmap, Chart.js Trend Canvas, Breakdowns, Ramp-Up & Exports
        await Page.Locator("nav.desktop-nav a[routerlink='/analytics']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Calm Analytics");
        await Expect(Page.GetByTestId("analytics-kpi-grid")).ToContainTextAsync("1 full");
        await Expect(Page.GetByTestId("consistency-heatmap")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("heatmap-year-select")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("trend-chart-canvas")).ToBeVisibleAsync();
        var cellCount = await Page.Locator(
                "[data-testid='consistency-heatmap'] .heat-cell:not(.is-pad)"
            )
            .CountAsync();
        Assert.IsTrue(
            cellCount >= 365,
            $"Expected 1-year heatmap (>= 365 cells), got {cellCount}."
        );

        await Page.GetByTestId("check-ramp-up-btn").ClickAsync();
        await Expect(Page.Locator("body")).ToContainTextAsync("ramp-up");

        var jsonDownloadTask = Page.WaitForDownloadAsync();
        await Page.GetByTestId("export-json-btn").ClickAsync();
        var jsonDownload = await jsonDownloadTask;
        StringAssert.EndsWith(jsonDownload.SuggestedFilename, ".json");

        var csvDownloadTask = Page.WaitForDownloadAsync();
        await Page.GetByTestId("export-csv-btn").ClickAsync();
        var csvDownload = await csvDownloadTask;
        StringAssert.EndsWith(csvDownload.SuggestedFilename, ".csv");

        // 3. Comprehensive Desktop Light & Dark + Mobile 360px Light & Dark Visual QA sweep across all 6 routes
        await CaptureVisualQaAsync("01-analytics-desktop-light");

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        await CaptureVisualQaAsync("02-analytics-desktop-dark");

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        AssertNoOverflow(await CheckOverflowAsync(), "/analytics (dark)");
        await CaptureVisualQaAsync("03-analytics-mobile-360-dark");

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Light" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        AssertNoOverflow(await CheckOverflowAsync(), "/analytics (light)");
        await CaptureVisualQaAsync("04-analytics-mobile-360-light");

        // Visit remaining 5 routes at 360px and 1280px for final comprehensive visual sign-off
        var routesToCapture = new[]
        {
            ("/today", "05-today"),
            ("/schedule", "06-schedule"),
            ("/goals", "07-goals"),
            ("/coach", "08-coach"),
            ("/settings", "09-settings"),
        };

        foreach (var (route, prefix) in routesToCapture)
        {
            await Page.SetViewportSizeAsync(1280, 800);
            await Page.GotoAsync($"{ServerUrl}{route}");
            await Page.WaitForTimeoutAsync(250);
            await CaptureVisualQaAsync($"{prefix}-desktop-light");

            await Page.SetViewportSizeAsync(360, 800);
            await Page.WaitForTimeoutAsync(200);
            AssertNoOverflow(await CheckOverflowAsync(), route);
            await CaptureVisualQaAsync($"{prefix}-mobile-360-light");
        }
    }

    private Task<bool> CheckOverflowAsync() =>
        Page.EvaluateAsync<bool>(
            @"() => document.documentElement.scrollWidth > window.innerWidth + 1 ||
                    Array.from(document.querySelectorAll('main mat-card, main section')).some(el => el.getBoundingClientRect().right > window.innerWidth + 1)"
        );

    private static void AssertNoOverflow(bool overflowed, string route) =>
        Assert.IsFalse(overflowed, $"Route '{route}' overflowed horizontally at 360x800.");
}
