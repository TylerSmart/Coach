using System.Text.Json;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class CoachAnalyticsE2ETests : E2ETestBase
{
    private async Task AssertTrendChartReadableAsync(string themeLabel)
    {
        var canvas = Page.GetByTestId("trend-chart-canvas");
        await Expect(canvas).ToBeVisibleAsync();
        await canvas.ScrollIntoViewIfNeededAsync();
        await Page.WaitForTimeoutAsync(80);

        var colorStats = await Page.EvaluateAsync<JsonElement>(
            @"() => {
                const canvas = document.querySelector('canvas[data-testid=""trend-chart-canvas""]');
                if (!canvas) return { ok: false, blueCount: 0, tealCount: 0 };
                const ctx = canvas.getContext('2d');
                if (!ctx) return { ok: false, blueCount: 0, tealCount: 0 };
                const data = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
                let blueCount = 0;
                let tealCount = 0;
                for (let i = 0; i < data.length; i += 4) {
                    const r = data[i], g = data[i + 1], b = data[i + 2], a = data[i + 3];
                    if (a < 180) continue;
                    if (b - r > 40 && b - g > 30 && b > 140) blueCount++;
                    if (g - r > 40 && g >= b - 5 && g > 95) tealCount++;
                }
                window.__trendBaseline = new Uint8ClampedArray(data);
                return { ok: true, blueCount, tealCount };
            }"
        );
        Assert.IsTrue(colorStats.GetProperty("ok").GetBoolean(), $"Canvas missing ({themeLabel}).");
        Assert.IsGreaterThan(
            0,
            colorStats.GetProperty("blueCount").GetInt32(),
            $"Expected vivid blue pixels for consistency series on trend-chart-canvas ({themeLabel})."
        );
        Assert.IsGreaterThan(
            0,
            colorStats.GetProperty("tealCount").GetInt32(),
            $"Expected vivid teal pixels for strength series on trend-chart-canvas ({themeLabel})."
        );

        var canvasBox = await canvas.BoundingBoxAsync();
        Assert.IsNotNull(canvasBox);
        await Page.Mouse.MoveAsync(
            canvasBox.X + canvasBox.Width - 20f,
            canvasBox.Y + (canvasBox.Height * 0.5f)
        );
        await Page.WaitForTimeoutAsync(120);

        var hoverStats = await Page.EvaluateAsync<JsonElement>(
            @"() => {
                const canvas = document.querySelector('canvas[data-testid=""trend-chart-canvas""]');
                const base = window.__trendBaseline;
                delete window.__trendBaseline;
                if (!canvas || !base) return { ok: false, changedCount: 0, contrastSpan: 0 };
                const ctx = canvas.getContext('2d');
                if (!ctx) return { ok: false, changedCount: 0, contrastSpan: 0 };
                const data = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
                let changedCount = 0;
                let minLum = 255;
                let maxLum = 0;
                for (let i = 0; i < data.length; i += 4) {
                    const diff =
                        Math.abs(data[i] - base[i]) +
                        Math.abs(data[i + 1] - base[i + 1]) +
                        Math.abs(data[i + 2] - base[i + 2]);
                    if (diff > 24 && data[i + 3] >= 200) {
                        changedCount++;
                        const lum = 0.2126 * data[i] + 0.7152 * data[i + 1] + 0.0722 * data[i + 2];
                        if (lum < minLum) minLum = lum;
                        if (lum > maxLum) maxLum = lum;
                    }
                }
                return { ok: true, changedCount, contrastSpan: maxLum - minLum };
            }"
        );
        Assert.IsTrue(
            hoverStats.GetProperty("ok").GetBoolean(),
            $"Hover check failed ({themeLabel})."
        );
        Assert.IsGreaterThan(
            200,
            hoverStats.GetProperty("changedCount").GetInt32(),
            $"Expected visible tooltip overlay when hovering rightmost trend point ({themeLabel})."
        );
        Assert.IsGreaterThan(
            150.0,
            hoverStats.GetProperty("contrastSpan").GetDouble(),
            $"Expected high-contrast tooltip text/background contrast span ({themeLabel})."
        );

        await Page.Mouse.MoveAsync(0, 0);
        await Page.WaitForTimeoutAsync(80);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AnalyticsDashboard_RendersChartsExportsAndFullAppPassesComprehensiveVisualQa()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        // 1. Seed a habit via Goals workspace + log a Full completion on Today Hub so Analytics has rich live signals
        await CreateHabitViaGoalsAsync("Morning Mobility");

        await Page.RunAndWaitForResponseAsync(
            async () =>
            {
                await Page.Locator("app-habit-check-in-card button", new() { HasText = "Done" })
                    .First.ClickAsync();
            },
            response =>
                response.Url.Contains("/logs", StringComparison.OrdinalIgnoreCase)
                && string.Equals(
                    response.Request.Method,
                    "POST",
                    StringComparison.OrdinalIgnoreCase
                )
                && response.Ok
        );

        // 2. Navigate to /analytics and verify KPIs, Timeframe-Synced Heatmap, Aligned Filter Row, Chart.js Trend Canvas, Breakdowns, Ramp-Up & Exports
        await Page.Locator("nav.desktop-nav a[routerlink='/analytics']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Calm Analytics");
        await Expect(Page.GetByTestId("analytics-kpi-grid")).ToContainTextAsync("1 full");
        await Expect(Page.GetByTestId("analytics-scope-select")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("heatmap-year-select")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("consistency-heatmap")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("trend-chart-canvas")).ToBeVisibleAsync();

        var heatmapCells = Page.Locator(
            "[data-testid='consistency-heatmap'] .heat-cell:not(.is-pad)"
        );
        await Expect(heatmapCells).ToHaveCountAsync(90);

        await Page.Locator(".range-pill", new() { HasText = "30 Days" }).ClickAsync();
        await Expect(heatmapCells).ToHaveCountAsync(30);

        await Page.Locator(".range-pill", new() { HasText = "1 Year" }).ClickAsync();
        await Expect(heatmapCells).ToHaveCountAsync(365);

        await Page.Locator(".range-pill", new() { HasText = "90 Days" }).ClickAsync();
        await Expect(heatmapCells).ToHaveCountAsync(90);

        var scopeWrapperBox = await Page.Locator(".habit-filter-field .mat-mdc-text-field-wrapper")
            .BoundingBoxAsync();
        var rangePillsBox = await Page.Locator(".range-pills").BoundingBoxAsync();
        var rampUpBtnBox = await Page.GetByTestId("check-ramp-up-btn").BoundingBoxAsync();
        Assert.IsNotNull(scopeWrapperBox);
        Assert.IsNotNull(rangePillsBox);
        Assert.IsNotNull(rampUpBtnBox);
        var scopeCenterY = scopeWrapperBox.Y + (scopeWrapperBox.Height / 2);
        var pillsCenterY = rangePillsBox.Y + (rangePillsBox.Height / 2);
        var rampBtnCenterY = rampUpBtnBox.Y + (rampUpBtnBox.Height / 2);
        Assert.IsLessThanOrEqualTo(
            3.0f,
            Math.Abs(scopeCenterY - pillsCenterY),
            $"Analytics Scope select vertical center ({scopeCenterY:F1}) drifted from range pills ({pillsCenterY:F1})."
        );
        Assert.IsLessThanOrEqualTo(
            3.0f,
            Math.Abs(scopeCenterY - rampBtnCenterY),
            $"Analytics Scope select vertical center ({scopeCenterY:F1}) drifted from Ramp-Up button ({rampBtnCenterY:F1})."
        );
        Assert.IsLessThanOrEqualTo(
            4.0f,
            Math.Abs(scopeWrapperBox.Height - rampUpBtnBox.Height),
            $"Analytics Scope select height ({scopeWrapperBox.Height:F1}) should match action buttons ({rampUpBtnBox.Height:F1})."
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
        await AssertTrendChartReadableAsync("light");
        await CaptureVisualQaAsync("01-analytics-desktop-light");

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        await AssertTrendChartReadableAsync("dark");
        await CaptureVisualQaAsync("02-analytics-desktop-dark");

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        AssertNoOverflow(await CheckOverflowAsync(), "/analytics (dark)");

        // Verify the 4 top action buttons align in a tidy 2x2 grid on 360px mobile
        var actionButtons = Page.GetByTestId("analytics-action-buttons").Locator("button");
        await Expect(actionButtons).ToHaveCountAsync(4);
        var b0 = await actionButtons.Nth(0).BoundingBoxAsync();
        var b1 = await actionButtons.Nth(1).BoundingBoxAsync();
        var b2 = await actionButtons.Nth(2).BoundingBoxAsync();
        var b3 = await actionButtons.Nth(3).BoundingBoxAsync();
        Assert.IsNotNull(b0);
        Assert.IsNotNull(b1);
        Assert.IsNotNull(b2);
        Assert.IsNotNull(b3);
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(b0.Width - b1.Width),
            $"Row 1 mobile analytics buttons widths differed ({b0.Width} vs {b1.Width})."
        );
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(b0.Y - b1.Y),
            $"Row 1 mobile analytics buttons were not on the same row ({b0.Y} vs {b1.Y})."
        );
        Assert.IsGreaterThan(
            b0.Y + 4f,
            b2.Y,
            $"Row 2 button should sit below row 1 ({b2.Y} vs {b0.Y})."
        );
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(b2.Width - b3.Width),
            $"Row 2 mobile analytics buttons widths differed ({b2.Width} vs {b3.Width})."
        );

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

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AnalyticsImportNotice_HeatmapBackfill_AndUnifiedLocalQuietHoursWork()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();
        await CreateHabitViaGoalsAsync("Evening Read");

        await Page.Locator("nav.desktop-nav a[routerlink='/analytics']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Analytics");
        await Expect(Page.GetByTestId("import-json-btn")).ToBeVisibleAsync();

        await Page.GetByTestId("check-ramp-up-btn").ClickAsync();
        await Expect(Page.GetByTestId("ramp-status-notice")).ToBeVisibleAsync();

        // Click past heatmap cell -> navigates to /today?date=... with backfill banner
        await Page.GetByTestId("consistency-heatmap")
            .Locator("button.heat-cell.is-clickable")
            .First.ClickAsync();
        await Expect(Page)
            .ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/today\?date="));
        await Expect(Page.GetByTestId("today-date-context-banner")).ToBeVisibleAsync();

        // Account Settings -> Notifications shows unified local Quiet Hours inputs (not UTC dropdowns)
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.GetByTestId("notifications-menu-item").ClickAsync();
        var prefsPanel = Page.GetByTestId("notification-preferences-panel");
        await Expect(prefsPanel).ToBeVisibleAsync();
        await Expect(prefsPanel.GetByTestId("pref-quiet-start-input")).ToBeVisibleAsync();
        await Expect(prefsPanel.GetByTestId("pref-quiet-end-input")).ToBeVisibleAsync();
    }
}
