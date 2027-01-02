using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Scheduling;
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

        await Page.Locator(".view-pill", new() { HasText = "7 Days" }).ClickAsync();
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

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task IgnoreConflictAndMultiDayAllDayEvents_WorkEndToEndAndRenderCleanly()
    {
        await using var isolatedServer = await PlaywrightServerFixture.StartAsync([
            "--GoogleCalendar:AllowPrivateNetworkIcs=true",
        ]);
        var baseUrl = isolatedServer.ServerUrl;

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var nowDenver = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, denverTz);
        var today = DateOnly.FromDateTime(nowDenver.DateTime);
        var tomorrow = today.AddDays(1);
        var endExclusive = tomorrow.AddDays(3);

        var busyStartUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(14, 0), denverTz);
        var busyEndUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(15, 0), denverTz);

        var icsPayload = string.Join(
            "\r\n",
            [
                "BEGIN:VCALENDAR",
                "VERSION:2.0",
                "PRODID:-//Coach E2E//EN",
                "BEGIN:VEVENT",
                "UID:e2e-personal-errand-1",
                "SUMMARY:Existing Personal Errand",
                $"DTSTART:{busyStartUtc:yyyyMMddTHHmmssZ}",
                $"DTEND:{busyEndUtc:yyyyMMddTHHmmssZ}",
                "END:VEVENT",
                "BEGIN:VEVENT",
                "UID:e2e-tomorrow-trip-1",
                "SUMMARY:Tomorrow Multi-Day Trip",
                $"DTSTART;VALUE=DATE:{tomorrow:yyyyMMdd}",
                $"DTEND;VALUE=DATE:{endExclusive:yyyyMMdd}",
                "END:VEVENT",
                "END:VCALENDAR",
                "",
            ]
        );

        using var icsServerCts = new CancellationTokenSource();
        using var icsListener = new TcpListener(IPAddress.Loopback, 0);
        icsListener.Start();
        var icsPort = ((IPEndPoint)icsListener.LocalEndpoint).Port;
        var icsTask = ServeIcsLoopAsync(icsListener, () => icsPayload, icsServerCts.Token);

        await using var denverContext = await Browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                TimezoneId = "America/Denver",
                ViewportSize = new ViewportSize { Width = 1280, Height = 800 },
            }
        );
        denverContext.SetDefaultTimeout(IsInteractiveDebugSession ? 0 : DefaultActionTimeoutMs);
        denverContext.SetDefaultNavigationTimeout(
            IsInteractiveDebugSession ? 0 : DefaultNavigationTimeoutMs
        );

        try
        {
            var page = await denverContext.NewPageAsync();
            var username = $"sched_{Guid.NewGuid():N}"[..12];
            var email = $"sched_{Guid.NewGuid():N}@example.com";
            const string password = "AppSecret123!";

            await page.GotoAsync($"{baseUrl}/login");
            await page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();

            var registerForm = page.Locator("form[aria-label='Create account form']");
            await registerForm.Locator("input[formcontrolname='username']").FillAsync(username);
            await registerForm.Locator("input[formcontrolname='email']").FillAsync(email);
            await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
            await registerForm
                .Locator("input[formcontrolname='confirmPassword']")
                .FillAsync(password);
            await registerForm.Locator("button[type='submit']").ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex(".*/today.*"), new() { Timeout = 15000 });

            using var apiClient = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var loginResp = await apiClient.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(email, password)
            );
            loginResp.EnsureSuccessStatusCode();
            var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>())!;
            apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                auth.Token
            );

            var prefsResp = await apiClient.PutAsJsonAsync(
                "/api/preferences",
                new UpdateCoachPreferencesRequest(TimeZoneId: "America/Denver")
            );
            prefsResp.EnsureSuccessStatusCode();

            var habitResp = await apiClient.PostAsJsonAsync(
                "/api/habits",
                new UpsertHabitRequest(Title: "Afternoon Mobility", EstimatedMinutes: 45)
            );
            habitResp.EnsureSuccessStatusCode();
            var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;

            var blockResp = await apiClient.PostAsJsonAsync(
                "/api/schedule/blocks",
                new CreateOrUpdateBlockRequest(
                    "Afternoon Mobility",
                    busyStartUtc,
                    busyStartUtc.AddMinutes(45),
                    HabitId: habit.Id
                )
            );
            blockResp.EnsureSuccessStatusCode();

            var icsCreateResp = await apiClient.PostAsJsonAsync(
                "/api/calendar/ics",
                new CreateIcsSubscriptionRequest(
                    "Personal E2E Feed",
                    $"http://127.0.0.1:{icsPort}/calendar.ics"
                )
            );
            icsCreateResp.EnsureSuccessStatusCode();

            await page.GotoAsync($"{baseUrl}/schedule");
            await Expect(page.Locator("h1")).ToContainTextAsync("Schedule");

            // Trigger calendar sync in Day view
            await page.RunAndWaitForResponseAsync(
                async () => await page.GetByTestId("sync-calendars-btn").ClickAsync(),
                r => r.Url.Contains("/api/calendar/sync") && r.Status == 200
            );

            await Expect(page.GetByTestId("schedule-conflict-banner")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("ignore-conflict-btn")).ToBeVisibleAsync();
            await Expect(page.Locator(".day-card").First)
                .ToContainTextAsync("Existing Personal Errand");
            await Expect(page.Locator(".day-card").First)
                .Not.ToContainTextAsync("Tomorrow Multi-Day Trip");

            // Switch to 7-Day view and verify tomorrow's 3-day all-day event spans only tomorrow..+2
            await page.Locator(".view-pill", new() { HasText = "7 Days" }).ClickAsync();
            var dayCards = page.Locator(".day-card");
            await Expect(dayCards).ToHaveCountAsync(7);
            await Expect(dayCards.Nth(0)).Not.ToContainTextAsync("Tomorrow Multi-Day Trip");
            await Expect(dayCards.Nth(1)).ToContainTextAsync("Tomorrow Multi-Day Trip");
            await Expect(dayCards.Nth(2)).ToContainTextAsync("Tomorrow Multi-Day Trip");
            await Expect(dayCards.Nth(3)).ToContainTextAsync("Tomorrow Multi-Day Trip");
            await Expect(dayCards.Nth(4)).Not.ToContainTextAsync("Tomorrow Multi-Day Trip");

            // Ignore conflict -> banner disappears and Overlap allowed chip appears
            await page.GetByTestId("ignore-conflict-btn").ClickAsync();
            await Expect(page.GetByTestId("schedule-conflict-banner")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("overlap-allowed-chip")).ToBeVisibleAsync();

            // Re-sync -> conflict remains ignored
            await page.RunAndWaitForResponseAsync(
                async () => await page.GetByTestId("sync-calendars-btn").ClickAsync(),
                r => r.Url.Contains("/api/calendar/sync") && r.Status == 200
            );
            await Expect(
                    page.Locator(
                        ".mat-mdc-snack-bar-container",
                        new() { HasText = "0 conflict(s) detected." }
                    )
                )
                .ToBeVisibleAsync();
            await Expect(page.GetByTestId("schedule-conflict-banner")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("overlap-allowed-chip")).ToBeVisibleAsync();

            // Restore conflict checks -> conflict banner returns
            await page.GetByTestId("restore-conflict-check-btn").ClickAsync();
            await Expect(page.GetByTestId("schedule-conflict-banner")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("ignore-conflict-btn")).ToBeVisibleAsync();

            // Verify 360px mobile viewport renders without horizontal overflow
            await page.SetViewportSizeAsync(360, 800);
            await page.WaitForTimeoutAsync(200);
            var mobileOverflow = await page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            );
            Assert.IsFalse(mobileOverflow, "Schedule planner overflowed horizontally at 360x800.");
        }
        finally
        {
            await icsServerCts.CancelAsync();
            icsListener.Stop();
            try
            {
                await icsTask;
            }
            catch
            {
                // Expected on listener shutdown
            }
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ScheduleTimeGrid_AndSingleBlockRoutine_WorkEndToEnd()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        var token = await Page.EvaluateAsync<string?>("() => localStorage.getItem('coach-token')");
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));
        using var apiClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var routineResp = await apiClient.PostAsJsonAsync(
            "/api/routines",
            new
            {
                name = "Morning Kickoff",
                preferredWindowStartLocal = "08:00",
                preferredWindowEndLocal = "11:00",
                scheduleAsSingleBlock = true,
            }
        );
        routineResp.EnsureSuccessStatusCode();
        var routineJson = await routineResp.Content.ReadFromJsonAsync<JsonElement>();
        var routineId = routineJson.GetProperty("id").GetString()!;

        foreach (var title in new[] { "Hydrate", "Mobility" })
        {
            var hResp = await apiClient.PostAsJsonAsync(
                "/api/habits",
                new
                {
                    title,
                    routineStackId = routineId,
                    estimatedMinutes = 20,
                    autoScheduleEnabled = false,
                }
            );
            hResp.EnsureSuccessStatusCode();
        }

        await Page.Locator("nav.desktop-nav a[routerlink='/schedule']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Schedule");

        await Page.RunAndWaitForResponseAsync(
            async () => await Page.Locator("button[aria-label='Next range']").ClickAsync(),
            r => r.Url.Contains("/api/schedule") && r.Status == 200
        );

        await Page.GetByTestId("propose-schedule-btn").ClickAsync();
        await Expect(Page.Locator("body")).ToContainTextAsync("Morning Kickoff");
        await Expect(Page.Locator("body")).ToContainTextAsync("40 min");

        await Page.GetByTestId("schedule-layout-grid-btn").ClickAsync();
        var timeGrid = Page.GetByTestId("schedule-time-grid");
        await Expect(timeGrid).ToBeVisibleAsync();
        await Expect(timeGrid.Locator(".grid-block", new() { HasText = "Morning Kickoff" }))
            .ToBeVisibleAsync();
        await Expect(timeGrid.GetByTestId("grid-block-resize-handle").First).ToBeVisibleAsync();

        // Switch to 7 Days while staying in Time Grid and assert pixel-exact header/column alignment
        await Page.RunAndWaitForResponseAsync(
            async () => await Page.Locator(".view-pill", new() { HasText = "7 Days" }).ClickAsync(),
            r => r.Url.Contains("/api/schedule") && r.Status == 200
        );

        var headers = timeGrid.Locator(".time-grid-day-head");
        var cols = timeGrid.Locator(".grid-day-col");
        await Expect(headers).ToHaveCountAsync(7);
        await Expect(cols).ToHaveCountAsync(7);
        var kickoffBlock = timeGrid.Locator(".grid-block", new() { HasText = "Morning Kickoff" });
        await Expect(kickoffBlock).ToBeVisibleAsync();

        var blockCheck = await Page.EvaluateAsync<JsonElement>(
            @"() => {
                const block = document.querySelector('[data-testid=""schedule-time-grid""] .grid-block');
                if (!block) return { ok: false };
                const handle = block.querySelector('[data-testid=""grid-block-resize-handle""]');
                const timeEl = block.querySelector('.grid-block-time');
                if (!handle || !timeEl) return { ok: false };
                const blockStyle = getComputedStyle(block);
                const handleStyle = getComputedStyle(handle);
                const blockRect = block.getBoundingClientRect();
                const timeRect = timeEl.getBoundingClientRect();
                return {
                    ok: true,
                    overflow: blockStyle.overflow,
                    handleBgImage: handleStyle.backgroundImage,
                    timeFitsVertically: timeRect.bottom <= blockRect.bottom - 1 + 0.5 && timeRect.height > 0,
                    blockBottom: blockRect.bottom,
                    timeBottom: timeRect.bottom
                };
            }"
        );
        Assert.IsTrue(blockCheck.GetProperty("ok").GetBoolean(), "Kickoff block/handle missing.");
        Assert.AreEqual("hidden", blockCheck.GetProperty("overflow").GetString());
        Assert.AreEqual("none", blockCheck.GetProperty("handleBgImage").GetString());
        Assert.IsTrue(
            blockCheck.GetProperty("timeFitsVertically").GetBoolean(),
            $"Block time label clipped vertically (timeBottom={blockCheck.GetProperty("timeBottom")}, blockBottom={blockCheck.GetProperty("blockBottom")})."
        );

        async Task AssertWeekGridColumnsAlignedAsync(string stage)
        {
            for (var i = 0; i < 7; i++)
            {
                var headBox = await headers.Nth(i).BoundingBoxAsync();
                var colBox = await cols.Nth(i).BoundingBoxAsync();
                Assert.IsNotNull(headBox, $"Missing header box at index {i} ({stage}).");
                Assert.IsNotNull(colBox, $"Missing column box at index {i} ({stage}).");
                Assert.IsLessThan(
                    0.5,
                    Math.Abs(headBox.X - colBox.X),
                    $"Column {i} X drifted ({stage}): header={headBox.X}, col={colBox.X}"
                );
                Assert.IsLessThan(
                    0.5,
                    Math.Abs(headBox.Width - colBox.Width),
                    $"Column {i} Width drifted ({stage}): header={headBox.Width}, col={colBox.Width}"
                );
            }
        }

        await AssertWeekGridColumnsAlignedAsync("desktop-initial");

        // Scroll vertically inside the grid scroll container -> headers stay sticky at top and aligned
        var scrollBody = timeGrid.Locator(".time-grid-scroll-body");
        await scrollBody.EvaluateAsync("el => { el.scrollTop = 600; }");
        await Page.WaitForTimeoutAsync(100);
        await AssertWeekGridColumnsAlignedAsync("desktop-scrolled-vertical");

        var scrollBodyBoxDesktop = await scrollBody.BoundingBoxAsync();
        var firstHeadDesktop = await headers.First.BoundingBoxAsync();
        Assert.IsNotNull(scrollBodyBoxDesktop);
        Assert.IsNotNull(firstHeadDesktop);
        Assert.IsLessThanOrEqualTo(
            2.0,
            Math.Abs(firstHeadDesktop.Y - scrollBodyBoxDesktop.Y),
            $"Header did not remain sticky at top of scroll body: headY={firstHeadDesktop.Y}, bodyY={scrollBodyBoxDesktop.Y}"
        );

        // Mobile 360x800: zero document horizontal overflow, un-trapped vertical scroll, no touch resize handle, & sticky axis
        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            mobileOverflow,
            "Schedule time grid overflowed page horizontally at 360x800."
        );
        await Expect(timeGrid.GetByTestId("grid-block-resize-handle").First).Not.ToBeVisibleAsync();
        var mobileScrollCheck = await scrollBody.EvaluateAsync<JsonElement>(
            "el => ({ scrollHeight: el.scrollHeight, clientHeight: el.clientHeight })"
        );
        Assert.IsLessThanOrEqualTo(
            mobileScrollCheck.GetProperty("clientHeight").GetInt32() + 2,
            mobileScrollCheck.GetProperty("scrollHeight").GetInt32(),
            "Mobile time-grid-scroll-body should not trap vertical scrolling inside an inner box."
        );

        await scrollBody.EvaluateAsync("el => { el.scrollLeft = 240; }");
        await Page.WaitForTimeoutAsync(100);
        await AssertWeekGridColumnsAlignedAsync("mobile-360-scrolled-horizontal");

        var scrollBodyBoxMobile = await scrollBody.BoundingBoxAsync();
        var axisHeadBoxMobile = await timeGrid.Locator(".time-grid-axis-head").BoundingBoxAsync();
        var axisBoxMobile = await timeGrid.Locator(".time-grid-axis").BoundingBoxAsync();
        Assert.IsNotNull(scrollBodyBoxMobile);
        Assert.IsNotNull(axisHeadBoxMobile);
        Assert.IsNotNull(axisBoxMobile);
        Assert.IsLessThanOrEqualTo(
            2.0,
            Math.Abs(axisBoxMobile.X - scrollBodyBoxMobile.X),
            $"Time axis did not stay sticky on left edge after horizontal scroll: axisX={axisBoxMobile.X}, bodyX={scrollBodyBoxMobile.X}"
        );
        Assert.IsLessThan(
            0.5,
            Math.Abs(axisHeadBoxMobile.X - axisBoxMobile.X),
            $"Axis corner head misaligned from axis after horizontal scroll: headX={axisHeadBoxMobile.X}, axisX={axisBoxMobile.X}"
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task OverlappingCalendars_AndVacationPassScheduleCleanup_WorkEndToEnd()
    {
        await using var isolatedServer = await PlaywrightServerFixture.StartAsync([
            "--GoogleCalendar:AllowPrivateNetworkIcs=true",
        ]);
        var baseUrl = isolatedServer.ServerUrl;

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var nowDenver = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, denverTz);
        var today = DateOnly.FromDateTime(nowDenver.DateTime);

        var workStart = DeterministicScheduler.LocalToUtc(today, new TimeOnly(10, 0), denverTz);
        var workEnd = DeterministicScheduler.LocalToUtc(today, new TimeOnly(11, 0), denverTz);
        var wifeStart = DeterministicScheduler.LocalToUtc(today, new TimeOnly(10, 15), denverTz);
        var wifeEnd = DeterministicScheduler.LocalToUtc(today, new TimeOnly(11, 15), denverTz);

        var workIcs = string.Join(
            "\r\n",
            [
                "BEGIN:VCALENDAR",
                "VERSION:2.0",
                "PRODID:-//Coach E2E//EN",
                "BEGIN:VEVENT",
                "UID:e2e-work-overlap-1",
                "SUMMARY:Work Architecture Sync",
                $"DTSTART:{workStart:yyyyMMddTHHmmssZ}",
                $"DTEND:{workEnd:yyyyMMddTHHmmssZ}",
                "END:VEVENT",
                "END:VCALENDAR",
                "",
            ]
        );
        var wifeIcs = string.Join(
            "\r\n",
            [
                "BEGIN:VCALENDAR",
                "VERSION:2.0",
                "PRODID:-//Coach E2E//EN",
                "BEGIN:VEVENT",
                "UID:e2e-wife-overlap-1",
                "SUMMARY:Wife Dentist Appointment",
                $"DTSTART:{wifeStart:yyyyMMddTHHmmssZ}",
                $"DTEND:{wifeEnd:yyyyMMddTHHmmssZ}",
                "END:VEVENT",
                "END:VCALENDAR",
                "",
            ]
        );

        using var cts = new CancellationTokenSource();
        using var workListener = new TcpListener(IPAddress.Loopback, 0);
        using var wifeListener = new TcpListener(IPAddress.Loopback, 0);
        workListener.Start();
        wifeListener.Start();
        var workPort = ((IPEndPoint)workListener.LocalEndpoint).Port;
        var wifePort = ((IPEndPoint)wifeListener.LocalEndpoint).Port;
        var workTask = ServeIcsLoopAsync(workListener, () => workIcs, cts.Token);
        var wifeTask = ServeIcsLoopAsync(wifeListener, () => wifeIcs, cts.Token);

        await using var ctx = await Browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                TimezoneId = "America/Denver",
                ViewportSize = new ViewportSize { Width = 1280, Height = 800 },
            }
        );
        ctx.SetDefaultTimeout(IsInteractiveDebugSession ? 0 : DefaultActionTimeoutMs);
        ctx.SetDefaultNavigationTimeout(IsInteractiveDebugSession ? 0 : DefaultNavigationTimeoutMs);

        try
        {
            var page = await ctx.NewPageAsync();
            var username = $"ovl_{Guid.NewGuid():N}"[..12];
            var email = $"ovl_{Guid.NewGuid():N}@example.com";
            const string password = "AppSecret123!";

            await page.GotoAsync($"{baseUrl}/login");
            await page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();
            var registerForm = page.Locator("form[aria-label='Create account form']");
            await registerForm.Locator("input[formcontrolname='username']").FillAsync(username);
            await registerForm.Locator("input[formcontrolname='email']").FillAsync(email);
            await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
            await registerForm
                .Locator("input[formcontrolname='confirmPassword']")
                .FillAsync(password);
            await registerForm.Locator("button[type='submit']").ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex(".*/today.*"), new() { Timeout = 15000 });

            using var apiClient = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var loginResp = await apiClient.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(email, password)
            );
            loginResp.EnsureSuccessStatusCode();
            var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>())!;
            apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                auth.Token
            );

            await apiClient.PutAsJsonAsync(
                "/api/preferences",
                new UpdateCoachPreferencesRequest(TimeZoneId: "America/Denver")
            );
            await apiClient.PostAsJsonAsync(
                "/api/calendar/ics",
                new CreateIcsSubscriptionRequest(
                    "Work Calendar",
                    $"http://127.0.0.1:{workPort}/work.ics"
                )
            );
            await apiClient.PostAsJsonAsync(
                "/api/calendar/ics",
                new CreateIcsSubscriptionRequest(
                    "Wife Calendar",
                    $"http://127.0.0.1:{wifePort}/wife.ics"
                )
            );

            var workHabitResp = await apiClient.PostAsJsonAsync(
                "/api/habits",
                new UpsertHabitRequest(Title: "Daily Work Standup Prep", EstimatedMinutes: 30)
            );
            workHabitResp.EnsureSuccessStatusCode();
            var workHabit = (await workHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

            await apiClient.PostAsJsonAsync(
                "/api/schedule/blocks",
                new CreateOrUpdateBlockRequest(
                    "Daily Work Standup Prep",
                    workStart.AddMinutes(30),
                    workStart.AddMinutes(60),
                    HabitId: workHabit.Id
                )
            );

            await page.GotoAsync($"{baseUrl}/schedule");
            await page.RunAndWaitForResponseAsync(
                async () => await page.GetByTestId("sync-calendars-btn").ClickAsync(),
                r => r.Url.Contains("/api/calendar/sync") && r.Status == 200
            );

            await page.GetByTestId("schedule-layout-grid-btn").ClickAsync();
            var timeGrid = page.GetByTestId("schedule-time-grid");
            await Expect(timeGrid).ToBeVisibleAsync();

            var workEvt = timeGrid.Locator(
                ".grid-external",
                new() { HasText = "Work Architecture Sync" }
            );
            var wifeEvt = timeGrid.Locator(
                ".grid-external",
                new() { HasText = "Wife Dentist Appointment" }
            );
            var coachBlk = timeGrid.Locator(
                ".grid-block",
                new() { HasText = "Daily Work Standup Prep" }
            );
            await Expect(workEvt).ToBeVisibleAsync();
            await Expect(wifeEvt).ToBeVisibleAsync();
            await Expect(coachBlk).ToBeVisibleAsync();

            // Side-by-side non-overlapping geometry across Work + Wife + Coach block
            var boxWork = await workEvt.BoundingBoxAsync();
            var boxWife = await wifeEvt.BoundingBoxAsync();
            var boxCoach = await coachBlk.BoundingBoxAsync();
            Assert.IsNotNull(boxWork);
            Assert.IsNotNull(boxWife);
            Assert.IsNotNull(boxCoach);
            var boxes = new[] { boxWork, boxWife, boxCoach }.OrderBy(b => b.X).ToArray();
            Assert.IsLessThanOrEqualTo(
                boxes[1].X + 1.5f,
                boxes[0].X + boxes[0].Width,
                $"Overlapping column 0 and 1 collided horizontally ({boxes[0].X}..{boxes[0].X + boxes[0].Width} vs {boxes[1].X})."
            );
            Assert.IsLessThanOrEqualTo(
                boxes[2].X + 1.5f,
                boxes[1].X + boxes[1].Width,
                $"Overlapping column 1 and 2 collided horizontally ({boxes[1].X}..{boxes[1].X + boxes[1].Width} vs {boxes[2].X})."
            );

            // Clicking an external event opens detail inspector showing overlapping events
            await workEvt.ClickAsync();
            var detailDialog = page.Locator("app-external-event-detail-dialog");
            await Expect(detailDialog).ToBeVisibleAsync();
            await Expect(detailDialog).ToContainTextAsync("Work Architecture Sync");
            await Expect(detailDialog).ToContainTextAsync("Wife Dentist Appointment");
            await Expect(detailDialog).ToContainTextAsync("Daily Work Standup Prep");
            await detailDialog.Locator("button.close-btn").ClickAsync();
            await Expect(detailDialog).Not.ToBeVisibleAsync();

            // Legend chip toggles visibility of Wife Calendar
            await Expect(page.GetByTestId("grid-calendar-legend")).ToBeVisibleAsync();
            await page.GetByTestId("grid-calendar-legend")
                .Locator(".grid-legend-chip", new() { HasText = "Wife Calendar" })
                .ClickAsync();
            await Expect(wifeEvt).ToHaveCountAsync(0);
            await page.GetByTestId("grid-calendar-legend")
                .Locator(".grid-legend-chip", new() { HasText = "Wife Calendar" })
                .ClickAsync();
            await Expect(wifeEvt).ToBeVisibleAsync();

            // Creating a Vacation Pass for Daily Work Standup Prep removes its scheduled block immediately
            var passResp = await apiClient.PostAsJsonAsync(
                "/api/habits/vacation-passes",
                new UpsertVacationPassRequest(
                    "Work Break",
                    today,
                    today.AddDays(2),
                    AppliesToAllHabits: false,
                    HabitIds: [workHabit.Id]
                )
            );
            passResp.EnsureSuccessStatusCode();
            await page.ReloadAsync();
            await page.GetByTestId("schedule-layout-grid-btn").ClickAsync();
            await Expect(
                    timeGrid.Locator(".grid-block", new() { HasText = "Daily Work Standup Prep" })
                )
                .ToHaveCountAsync(0);
        }
        finally
        {
            await cts.CancelAsync();
            workListener.Stop();
            wifeListener.Stop();
            try
            {
                await Task.WhenAll(workTask, wifeTask);
            }
            catch
            {
                // Expected on listener shutdown
            }
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task CustomAndSharedGoalGoogleCalendars_SelectCreateShareSyncAndMobileRender()
    {
        var stubLock = new object();
        var stubCalendars = new List<(string Id, string Summary, bool Primary, string AccessRole)>
        {
            ("primary", "Personal", true, "owner"),
            ("shared-partner-cal", "Shared With Partner", false, "writer"),
            ("readonly-holidays", "Holidays", false, "reader"),
        };
        var stubShares = new List<(string CalendarId, string Email, string Role)>();
        var stubEvents = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var calSeq = 0;
        var evtSeq = 0;

        using var googleListener = new TcpListener(IPAddress.Loopback, 0);
        googleListener.Start();
        var googlePort = ((IPEndPoint)googleListener.LocalEndpoint).Port;
        var googleBase = $"http://127.0.0.1:{googlePort}";
        using var stubCts = new CancellationTokenSource();

        var stubTask = ServeGoogleStubLoopAsync(
            googleListener,
            (method, pathAndQuery, body) =>
            {
                var path = pathAndQuery.Split('?')[0];
                if (method == "POST" && path == "/token")
                {
                    return (
                        200,
                        """{"access_token":"e2e-access","refresh_token":"e2e-refresh","expires_in":3600}"""
                    );
                }

                if (method == "GET" && path == "/calendar/v3/users/me/calendarList")
                {
                    lock (stubLock)
                    {
                        var items = stubCalendars.Select(c => new
                        {
                            id = c.Id,
                            summary = c.Summary,
                            primary = c.Primary,
                            accessRole = c.AccessRole,
                        });
                        return (200, JsonSerializer.Serialize(new { items }));
                    }
                }

                if (method == "POST" && path == "/calendar/v3/calendars")
                {
                    using var doc = JsonDocument.Parse(body);
                    var summary = doc.RootElement.GetProperty("summary").GetString() ?? "Custom";
                    lock (stubLock)
                    {
                        var id = string.Equals(summary, "Coach", StringComparison.OrdinalIgnoreCase)
                            ? "coach-default-e2e"
                            : $"custom-e2e-{++calSeq}";
                        stubCalendars.Add((id, summary, false, "owner"));
                        return (200, JsonSerializer.Serialize(new { id, summary }));
                    }
                }

                var aclParts = path.Split('/');
                if (
                    method == "POST"
                    && aclParts.Length == 6
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "acl"
                )
                {
                    var calId = Uri.UnescapeDataString(aclParts[4]);
                    using var doc = JsonDocument.Parse(body);
                    var role = doc.RootElement.GetProperty("role").GetString() ?? "writer";
                    var email =
                        doc.RootElement.GetProperty("scope").GetProperty("value").GetString()
                        ?? string.Empty;
                    lock (stubLock)
                    {
                        stubShares.Add((calId, email, role));
                    }
                    return (200, """{"id":"acl-e2e-1"}""");
                }

                if (
                    method == "GET"
                    && aclParts.Length == 6
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "events"
                )
                {
                    return (200, """{"items":[]}""");
                }

                if (
                    method == "POST"
                    && aclParts.Length == 6
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "events"
                )
                {
                    var calId = Uri.UnescapeDataString(aclParts[4]);
                    using var doc = JsonDocument.Parse(body);
                    var summary = doc.RootElement.GetProperty("summary").GetString() ?? "Block";
                    lock (stubLock)
                    {
                        var id = $"evt-e2e-{++evtSeq}";
                        if (!stubEvents.TryGetValue(calId, out var calEvts))
                        {
                            calEvts = new Dictionary<string, string>(StringComparer.Ordinal);
                            stubEvents[calId] = calEvts;
                        }
                        calEvts[id] = summary;
                        return (200, JsonSerializer.Serialize(new { id, summary }));
                    }
                }

                if (
                    method == "DELETE"
                    && aclParts.Length == 7
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "events"
                )
                {
                    var calId = Uri.UnescapeDataString(aclParts[4]);
                    var evtId = Uri.UnescapeDataString(aclParts[6]);
                    lock (stubLock)
                    {
                        if (stubEvents.TryGetValue(calId, out var calEvts))
                        {
                            calEvts.Remove(evtId);
                        }
                    }
                    return (204, string.Empty);
                }

                return (404, """{"error":"not_found"}""");
            },
            stubCts.Token
        );

        await using var isolatedServer = await PlaywrightServerFixture.StartAsync([
            "--GoogleCalendar:ClientId=e2e-google-client-id",
            "--GoogleCalendar:ClientSecret=e2e-google-client-secret",
            $"--GoogleCalendar:TokenEndpoint={googleBase}/token",
            $"--GoogleCalendar:CalendarApiBaseUrl={googleBase}/calendar/v3",
        ]);
        var baseUrl = isolatedServer.ServerUrl;

        try
        {
            var suffix = Guid.NewGuid().ToString("N")[..6];
            var ownerUser = $"calown_{suffix}";
            var ownerEmail = $"{ownerUser}@example.com";
            var collabUser = $"calcol_{suffix}";
            var collabEmail = $"{collabUser}@example.com";
            const string password = "AppSecret123!";

            await Page.SetViewportSizeAsync(1280, 800);
            await Page.GotoAsync($"{baseUrl}/login");
            await Page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();
            var registerForm = Page.Locator("form[aria-label='Create account form']");
            await registerForm.Locator("input[formcontrolname='username']").FillAsync(ownerUser);
            await registerForm.Locator("input[formcontrolname='email']").FillAsync(ownerEmail);
            await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
            await registerForm
                .Locator("input[formcontrolname='confirmPassword']")
                .FillAsync(password);
            await registerForm.Locator("button[type='submit']").ClickAsync();
            await Expect(Page).ToHaveURLAsync(new Regex(".*/today.*"), new() { Timeout = 15000 });

            // Register collaborator & connect Google for both via API
            using var apiHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var ownerApi = new HttpClient(apiHandler) { BaseAddress = new Uri(baseUrl) };
            var ownerLogin = (
                await (
                    await ownerApi.PostAsJsonAsync(
                        "/api/auth/login",
                        new LoginRequest(ownerEmail, password)
                    )
                ).Content.ReadFromJsonAsync<AuthResponse>()
            )!;
            ownerApi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                ownerLogin.Token
            );

            using var collabApiHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var collabApi = new HttpClient(collabApiHandler)
            {
                BaseAddress = new Uri(baseUrl),
            };
            var collabReg = (
                await (
                    await collabApi.PostAsJsonAsync(
                        "/api/auth/register",
                        new RegisterRequest(collabEmail, collabUser, password)
                    )
                ).Content.ReadFromJsonAsync<AuthResponse>()
            )!;
            collabApi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                collabReg.Token
            );

            async Task ConnectStubGoogleAsync(HttpClient client)
            {
                var start = (
                    await (
                        await client.PostAsJsonAsync("/api/calendar/google/start", new { })
                    ).Content.ReadFromJsonAsync<GoogleOAuthStartResponse>()
                )!;
                var query = new Uri(start.AuthorizationUrl!).Query;
                var state = Uri.UnescapeDataString(
                    query.TrimStart('?').Split('&').First(p => p.StartsWith("state="))[
                        "state=".Length..
                    ]
                );
                var cb = await client.GetAsync(
                    $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=stub-code"
                );
                Assert.AreEqual(HttpStatusCode.Redirect, cb.StatusCode);
            }

            await ConnectStubGoogleAsync(ownerApi);
            await ConnectStubGoogleAsync(collabApi);

            // 1. Navigate to Goals, create a Goal assigned to existing shared writable calendar
            await Page.GotoAsync($"{baseUrl}/goals");
            await Expect(Page.Locator("h1")).ToContainTextAsync("Goals");
            await Page.GetByTestId("create-goal-btn").ClickAsync();
            var goalDialog = Page.Locator("app-goal-dialog");
            await goalDialog.Locator("input[formcontrolname='title']").FillAsync("Climbing Team");
            await goalDialog
                .Locator(".mat-step-header", new() { HasText = "Calendars" })
                .ClickAsync();
            await goalDialog.GetByTestId("goal-target-calendar-select").ClickAsync();
            await Page.Locator("mat-option", new() { HasText = "Shared With Partner" })
                .ClickAsync();
            await goalDialog.GetByTestId("goal-submit-btn").ClickAsync();
            await Expect(goalDialog).Not.ToBeVisibleAsync();

            var goalCard = Page.Locator("mat-card.goal-card", new() { HasText = "Climbing Team" });
            await Expect(goalCard).ToContainTextAsync("Shared With Partner");

            // 2. Invite collaborator and have them accept via API
            var goalList = (await ownerApi.GetFromJsonAsync<List<GoalDto>>("/api/goals"))!;
            var createdGoal = goalList.First(g => g.Title == "Climbing Team");
            var invite = (
                await (
                    await ownerApi.PostAsJsonAsync(
                        $"/api/sharing/goals/{createdGoal.Id}/invite",
                        new InviteShareMemberRequest(collabUser, ShareRole.Collaborator)
                    )
                ).Content.ReadFromJsonAsync<SharedMemberDto>()
            )!;
            var acceptResp = await collabApi.PostAsJsonAsync(
                $"/api/sharing/invitations/{invite.ShareId}/respond",
                new RespondToShareInvitationRequest(SharedItemType.Goal, true)
            );
            acceptResp.EnsureSuccessStatusCode();

            // 3. Reload Goals, edit shared goal -> create & share a new custom Google calendar via quick-pick chip
            await Page.SetViewportSizeAsync(1440, 900);
            await Page.ReloadAsync();
            goalCard = Page.Locator("mat-card.goal-card", new() { HasText = "Climbing Team" });
            await goalCard.Locator("button[aria-label='Edit goal']").ClickAsync();
            await Expect(goalDialog).ToBeVisibleAsync();
            await goalDialog
                .Locator(".mat-step-header", new() { HasText = "Calendars" })
                .ClickAsync();
            await goalDialog.GetByTestId("goal-toggle-create-calendar-btn").ClickAsync();
            await Expect(goalDialog.GetByTestId("goal-create-calendar-panel")).ToBeVisibleAsync();
            await goalDialog.GetByTestId("share-cal-member-chip").First.ClickAsync();
            await Expect(goalDialog.GetByTestId("new-google-cal-share-email-input"))
                .ToHaveValueAsync(collabEmail);
            await Page.WaitForTimeoutAsync(200);
            await CaptureVisualQaAsync("goal-cal-step4-1440-light", fullPage: false);

            var desktopGeom = await Page.EvaluateAsync<JsonElement>(
                @"() => {
                    const iconBtns = Array.from(document.querySelectorAll('app-goal-dialog button.mat-mdc-icon-button'))
                        .filter(el => el.offsetParent !== null)
                        .map(el => {
                            const r = el.getBoundingClientRect();
                            return { aria: el.getAttribute('aria-label'), w: r.width, h: r.height, diff: Math.abs(r.width - r.height) };
                        });
                    const ovalBtns = iconBtns.filter(b => b.diff > 1.5);
                    const overflow = document.documentElement.scrollWidth > window.innerWidth + 1;
                    const dlgSurface = document.querySelector('app-goal-dialog');
                    const dlgOverflow = dlgSurface ? dlgSurface.scrollWidth > dlgSurface.clientWidth + 2 : false;
                    return { iconBtnCount: iconBtns.length, ovalBtns, overflow, dlgOverflow };
                }"
            );
            Assert.IsFalse(
                desktopGeom.GetProperty("overflow").GetBoolean(),
                "Desktop page overflowed."
            );
            Assert.IsFalse(
                desktopGeom.GetProperty("dlgOverflow").GetBoolean(),
                "Desktop dialog overflowed."
            );
            Assert.AreEqual(
                0,
                desktopGeom.GetProperty("ovalBtns").GetArrayLength(),
                $"Found non-square icon buttons: {desktopGeom.GetProperty("ovalBtns")}"
            );

            await goalDialog.GetByTestId("new-google-cal-name-input").FillAsync("Coach — Climbing");
            await goalDialog.GetByTestId("create-google-cal-submit-btn").ClickAsync();
            await Expect(goalDialog.GetByTestId("goal-create-calendar-panel")).ToHaveCountAsync(0);
            await goalDialog.GetByTestId("goal-submit-btn").ClickAsync();
            await Expect(goalDialog).Not.ToBeVisibleAsync();

            await Expect(goalCard).ToContainTextAsync("Coach — Climbing");
            lock (stubLock)
            {
                Assert.IsTrue(
                    stubShares.Any(s => s.Email == collabEmail && s.Role == "writer"),
                    "Expected new custom Google calendar to be shared with collaborator email."
                );
            }

            // 4. Create a milestone block and confirm -> verify block chip & outbound stub write
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var ms = (
                await (
                    await ownerApi.PostAsJsonAsync(
                        $"/api/goals/{createdGoal.Id}/milestones",
                        new UpsertGoalMilestoneRequest(
                            "Pack chalk bag",
                            DueDate: today,
                            EstimatedMinutes: 30
                        )
                    )
                ).Content.ReadFromJsonAsync<GoalMilestoneDto>()
            )!;
            var startUtc = DateTimeOffset.UtcNow.Date.AddHours(16);
            var blockResp = await ownerApi.PostAsJsonAsync(
                "/api/schedule/blocks",
                new CreateOrUpdateBlockRequest(
                    "Pack chalk bag",
                    startUtc,
                    startUtc.AddMinutes(30),
                    GoalMilestoneId: ms.Id
                )
            );
            blockResp.EnsureSuccessStatusCode();
            var block = (await blockResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;
            var confirmResp = await ownerApi.PostAsJsonAsync(
                "/api/schedule/confirm",
                new ConfirmScheduleBlocksRequest(BlockIds: [block.Id], SyncToGoogleCalendar: true)
            );
            confirmResp.EnsureSuccessStatusCode();

            await Page.GotoAsync($"{baseUrl}/schedule?date={block.LocalDate:yyyy-MM-dd}");
            await Expect(Page.GetByTestId("block-target-calendar-chip").First)
                .ToContainTextAsync("Coach — Climbing");
            await Page.WaitForTimeoutAsync(200);
            await CaptureVisualQaAsync("schedule-custom-cal-1440-light", fullPage: false);

            lock (stubLock)
            {
                Assert.IsTrue(
                    stubEvents.TryGetValue("custom-e2e-1", out var evts)
                        && evts.Values.Contains("Pack chalk bag"),
                    "Expected confirmed milestone block to be written to custom-e2e-1."
                );
            }

            // 5. Verify collaborator's Goal view stays isolated from owner's target calendar
            var collabGoal = (
                await collabApi.GetFromJsonAsync<GoalDto>($"/api/goals/{createdGoal.Id}")
            )!;
            Assert.IsNull(collabGoal.TargetCalendarId);

            // 6. Verify 1440px Dark and 360px mobile Light/Dark overflow & visual QA on Goal Dialog Step 4
            await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
            await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
            await Page.WaitForTimeoutAsync(150);
            await CaptureVisualQaAsync("schedule-custom-cal-1440-dark", fullPage: false);

            await Page.GotoAsync($"{baseUrl}/goals");
            await Page.Locator("mat-card.goal-card", new() { HasText = "Climbing Team" })
                .Locator("button[aria-label='Edit goal']")
                .ClickAsync();
            await Expect(goalDialog).ToBeVisibleAsync();
            await goalDialog
                .Locator(".mat-step-header", new() { HasText = "Calendars" })
                .ClickAsync();
            await goalDialog.GetByTestId("goal-toggle-create-calendar-btn").ClickAsync();
            await Expect(goalDialog.GetByTestId("goal-create-calendar-panel")).ToBeVisibleAsync();
            await Page.WaitForTimeoutAsync(200);
            await CaptureVisualQaAsync("goal-cal-step4-1440-dark", fullPage: false);

            await Page.SetViewportSizeAsync(360, 800);
            await Page.WaitForTimeoutAsync(250);
            await CaptureVisualQaAsync("goal-cal-step4-360-dark", fullPage: false);
            var mobileGeomDark = await Page.EvaluateAsync<JsonElement>(
                @"() => {
                    const iconBtns = Array.from(document.querySelectorAll('app-goal-dialog button.mat-mdc-icon-button'))
                        .filter(el => el.offsetParent !== null)
                        .map(el => {
                            const r = el.getBoundingClientRect();
                            return { aria: el.getAttribute('aria-label'), w: r.width, h: r.height, diff: Math.abs(r.width - r.height) };
                        });
                    return {
                        overflow: document.documentElement.scrollWidth > window.innerWidth + 1,
                        ovalBtns: iconBtns.filter(b => b.diff > 1.5),
                    };
                }"
            );
            Assert.IsFalse(
                mobileGeomDark.GetProperty("overflow").GetBoolean(),
                "Goal dialog Step 4 overflowed horizontally at 360px viewport."
            );
            Assert.AreEqual(
                0,
                mobileGeomDark.GetProperty("ovalBtns").GetArrayLength(),
                $"Found non-square icon buttons at 360px: {mobileGeomDark.GetProperty("ovalBtns")}"
            );

            await goalDialog.Locator("button[aria-label='Close goal dialog']").ClickAsync();
            await Expect(goalDialog).Not.ToBeVisibleAsync();
            await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
            await Page.Locator("button[role='menuitem']", new() { HasText = "Light" }).ClickAsync();
            await Page.Locator("mat-card.goal-card", new() { HasText = "Climbing Team" })
                .Locator("button[aria-label='Edit goal']")
                .ClickAsync();
            await Expect(goalDialog).ToBeVisibleAsync();
            await goalDialog
                .Locator(".mat-step-header", new() { HasText = "Calendars" })
                .ClickAsync();
            await goalDialog.GetByTestId("goal-toggle-create-calendar-btn").ClickAsync();
            await Expect(goalDialog.GetByTestId("goal-create-calendar-panel")).ToBeVisibleAsync();
            await Page.WaitForTimeoutAsync(250);
            await CaptureVisualQaAsync("goal-cal-step4-360-light", fullPage: false);
        }
        finally
        {
            await stubCts.CancelAsync();
            googleListener.Stop();
            try
            {
                await stubTask;
            }
            catch
            {
                // Expected on listener shutdown
            }
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task StandaloneHabitCustomGoogleCalendar_SelectCreateSyncAndMobileRender()
    {
        var stubLock = new object();
        var stubCalendars = new List<(string Id, string Summary, bool Primary, string AccessRole)>
        {
            ("primary", "Personal", true, "owner"),
            ("shared-partner-cal", "Shared With Partner", false, "writer"),
            ("readonly-holidays", "Holidays", false, "reader"),
        };
        var stubShares = new List<(string CalendarId, string Email, string Role)>();
        var stubEvents = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var calSeq = 0;
        var evtSeq = 0;

        using var googleListener = new TcpListener(IPAddress.Loopback, 0);
        googleListener.Start();
        var googlePort = ((IPEndPoint)googleListener.LocalEndpoint).Port;
        var googleBase = $"http://127.0.0.1:{googlePort}";
        using var stubCts = new CancellationTokenSource();

        var stubTask = ServeGoogleStubLoopAsync(
            googleListener,
            (method, pathAndQuery, body) =>
            {
                var path = pathAndQuery.Split('?')[0];
                if (method == "POST" && path == "/token")
                {
                    return (
                        200,
                        """{"access_token":"e2e-access","refresh_token":"e2e-refresh","expires_in":3600}"""
                    );
                }

                if (method == "GET" && path == "/calendar/v3/users/me/calendarList")
                {
                    lock (stubLock)
                    {
                        var items = stubCalendars.Select(c => new
                        {
                            id = c.Id,
                            summary = c.Summary,
                            primary = c.Primary,
                            accessRole = c.AccessRole,
                        });
                        return (200, JsonSerializer.Serialize(new { items }));
                    }
                }

                if (method == "POST" && path == "/calendar/v3/calendars")
                {
                    using var doc = JsonDocument.Parse(body);
                    var summary = doc.RootElement.GetProperty("summary").GetString() ?? "Custom";
                    lock (stubLock)
                    {
                        var id = string.Equals(summary, "Coach", StringComparison.OrdinalIgnoreCase)
                            ? "coach-default-e2e"
                            : $"custom-hab-e2e-{++calSeq}";
                        stubCalendars.Add((id, summary, false, "owner"));
                        return (200, JsonSerializer.Serialize(new { id, summary }));
                    }
                }

                var aclParts = path.Split('/');
                if (
                    method == "POST"
                    && aclParts.Length == 6
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "acl"
                )
                {
                    var calId = Uri.UnescapeDataString(aclParts[4]);
                    using var doc = JsonDocument.Parse(body);
                    var role = doc.RootElement.GetProperty("role").GetString() ?? "writer";
                    var email =
                        doc.RootElement.GetProperty("scope").GetProperty("value").GetString()
                        ?? string.Empty;
                    lock (stubLock)
                    {
                        stubShares.Add((calId, email, role));
                    }
                    return (200, """{"id":"acl-hab-e2e-1"}""");
                }

                if (
                    method == "GET"
                    && aclParts.Length == 6
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "events"
                )
                {
                    return (200, """{"items":[]}""");
                }

                if (
                    method == "POST"
                    && aclParts.Length == 6
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "events"
                )
                {
                    var calId = Uri.UnescapeDataString(aclParts[4]);
                    using var doc = JsonDocument.Parse(body);
                    var summary = doc.RootElement.GetProperty("summary").GetString() ?? "Block";
                    lock (stubLock)
                    {
                        var id = $"evt-hab-e2e-{++evtSeq}";
                        if (!stubEvents.TryGetValue(calId, out var calEvts))
                        {
                            calEvts = new Dictionary<string, string>(StringComparer.Ordinal);
                            stubEvents[calId] = calEvts;
                        }
                        calEvts[id] = summary;
                        return (200, JsonSerializer.Serialize(new { id, summary }));
                    }
                }

                if (
                    method == "DELETE"
                    && aclParts.Length == 7
                    && aclParts[3] == "calendars"
                    && aclParts[5] == "events"
                )
                {
                    var calId = Uri.UnescapeDataString(aclParts[4]);
                    var evtId = Uri.UnescapeDataString(aclParts[6]);
                    lock (stubLock)
                    {
                        if (stubEvents.TryGetValue(calId, out var calEvts))
                        {
                            calEvts.Remove(evtId);
                        }
                    }
                    return (204, string.Empty);
                }

                return (404, """{"error":"not_found"}""");
            },
            stubCts.Token
        );

        await using var isolatedServer = await PlaywrightServerFixture.StartAsync([
            "--GoogleCalendar:ClientId=e2e-google-client-id",
            "--GoogleCalendar:ClientSecret=e2e-google-client-secret",
            $"--GoogleCalendar:TokenEndpoint={googleBase}/token",
            $"--GoogleCalendar:CalendarApiBaseUrl={googleBase}/calendar/v3",
        ]);
        var baseUrl = isolatedServer.ServerUrl;

        try
        {
            var suffix = Guid.NewGuid().ToString("N")[..6];
            var ownerUser = $"habown_{suffix}";
            var ownerEmail = $"{ownerUser}@example.com";
            var collabUser = $"habcol_{suffix}";
            var collabEmail = $"{collabUser}@example.com";
            const string password = "AppSecret123!";

            await Page.SetViewportSizeAsync(1440, 900);
            await Page.GotoAsync($"{baseUrl}/login");
            await Page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();
            var registerForm = Page.Locator("form[aria-label='Create account form']");
            await registerForm.Locator("input[formcontrolname='username']").FillAsync(ownerUser);
            await registerForm.Locator("input[formcontrolname='email']").FillAsync(ownerEmail);
            await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
            await registerForm
                .Locator("input[formcontrolname='confirmPassword']")
                .FillAsync(password);
            await registerForm.Locator("button[type='submit']").ClickAsync();
            await Expect(Page).ToHaveURLAsync(new Regex(".*/today.*"), new() { Timeout = 15000 });

            using var apiHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var ownerApi = new HttpClient(apiHandler) { BaseAddress = new Uri(baseUrl) };
            var ownerLogin = (
                await (
                    await ownerApi.PostAsJsonAsync(
                        "/api/auth/login",
                        new LoginRequest(ownerEmail, password)
                    )
                ).Content.ReadFromJsonAsync<AuthResponse>()
            )!;
            ownerApi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                ownerLogin.Token
            );

            using var collabApiHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var collabApi = new HttpClient(collabApiHandler)
            {
                BaseAddress = new Uri(baseUrl),
            };
            var collabReg = (
                await (
                    await collabApi.PostAsJsonAsync(
                        "/api/auth/register",
                        new RegisterRequest(collabEmail, collabUser, password)
                    )
                ).Content.ReadFromJsonAsync<AuthResponse>()
            )!;
            collabApi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                collabReg.Token
            );

            async Task ConnectStubGoogleAsync(HttpClient client)
            {
                var start = (
                    await (
                        await client.PostAsJsonAsync("/api/calendar/google/start", new { })
                    ).Content.ReadFromJsonAsync<GoogleOAuthStartResponse>()
                )!;
                var query = new Uri(start.AuthorizationUrl!).Query;
                var state = Uri.UnescapeDataString(
                    query.TrimStart('?').Split('&').First(p => p.StartsWith("state="))[
                        "state=".Length..
                    ]
                );
                var cb = await client.GetAsync(
                    $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=stub-code"
                );
                Assert.AreEqual(HttpStatusCode.Redirect, cb.StatusCode);
            }

            await ConnectStubGoogleAsync(ownerApi);
            await ConnectStubGoogleAsync(collabApi);

            // 1. Create a standalone habit assigned to existing shared writable calendar
            await Page.GotoAsync($"{baseUrl}/goals");
            await Page.GetByTestId("create-habit-btn").ClickAsync();
            var habitDialog = Page.Locator("app-habit-dialog");
            await Expect(habitDialog).ToBeVisibleAsync();
            await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Evening Walk");
            await habitDialog
                .Locator(".mat-step-header", new() { HasText = "Schedule" })
                .ClickAsync();
            await habitDialog.GetByTestId("habit-target-calendar-select").ClickAsync();
            await Page.Locator("mat-option", new() { HasText = "Shared With Partner" })
                .ClickAsync();
            await habitDialog.GetByTestId("habit-submit-btn").ClickAsync();
            await Expect(habitDialog).Not.ToBeVisibleAsync();

            await Page.Locator(".mat-mdc-tab", new() { HasText = "Habits" }).ClickAsync();
            var habitCard = Page.Locator("mat-card.item-card", new() { HasText = "Evening Walk" });
            await Expect(habitCard).ToContainTextAsync("Shared With Partner");

            // 2. Invite collaborator on standalone habit & accept via API
            var habitsList = (await ownerApi.GetFromJsonAsync<List<HabitDto>>("/api/habits"))!;
            var createdHabit = habitsList.First(h => h.Title == "Evening Walk");
            var invite = (
                await (
                    await ownerApi.PostAsJsonAsync(
                        $"/api/sharing/habits/{createdHabit.Id}/invite",
                        new InviteShareMemberRequest(collabUser, ShareRole.Collaborator)
                    )
                ).Content.ReadFromJsonAsync<SharedMemberDto>()
            )!;
            var acceptResp = await collabApi.PostAsJsonAsync(
                $"/api/sharing/invitations/{invite.ShareId}/respond",
                new RespondToShareInvitationRequest(SharedItemType.Habit, true)
            );
            acceptResp.EnsureSuccessStatusCode();

            // 3. Edit standalone habit -> create & share new custom Google Calendar via quick-pick chip
            await Page.ReloadAsync();
            await Page.Locator(".mat-mdc-tab", new() { HasText = "Habits" }).ClickAsync();
            habitCard = Page.Locator("mat-card.item-card", new() { HasText = "Evening Walk" });
            await habitCard.Locator("button[aria-label='Edit habit']").ClickAsync();
            await Expect(habitDialog).ToBeVisibleAsync();
            await habitDialog
                .Locator(".mat-step-header", new() { HasText = "Schedule" })
                .ClickAsync();
            await habitDialog.GetByTestId("habit-toggle-create-calendar-btn").ClickAsync();
            await Expect(habitDialog.GetByTestId("habit-create-calendar-panel")).ToBeVisibleAsync();
            await habitDialog.GetByTestId("habit-share-cal-member-chip").First.ClickAsync();
            await Expect(habitDialog.GetByTestId("habit-new-google-cal-share-email-input"))
                .ToHaveValueAsync(collabEmail);
            await Page.WaitForTimeoutAsync(200);
            await CaptureVisualQaAsync("habit-cal-step4-1440-light", fullPage: false);

            var desktopGeom = await Page.EvaluateAsync<JsonElement>(
                @"() => {
                    const iconBtns = Array.from(document.querySelectorAll('app-habit-dialog button.mat-mdc-icon-button'))
                        .filter(el => el.offsetParent !== null)
                        .map(el => {
                            const r = el.getBoundingClientRect();
                            return { aria: el.getAttribute('aria-label'), w: r.width, h: r.height, diff: Math.abs(r.width - r.height) };
                        });
                    const ovalBtns = iconBtns.filter(b => b.diff > 1.5);
                    return {
                        overflow: document.documentElement.scrollWidth > window.innerWidth + 1,
                        ovalBtns,
                    };
                }"
            );
            Assert.IsFalse(desktopGeom.GetProperty("overflow").GetBoolean());
            Assert.AreEqual(0, desktopGeom.GetProperty("ovalBtns").GetArrayLength());

            await habitDialog
                .GetByTestId("habit-new-google-cal-name-input")
                .FillAsync("Coach — Evening Walk");
            await habitDialog.GetByTestId("habit-create-google-cal-submit-btn").ClickAsync();
            await Expect(habitDialog.GetByTestId("habit-create-calendar-panel"))
                .ToHaveCountAsync(0);
            await habitDialog.GetByTestId("habit-submit-btn").ClickAsync();
            await Expect(habitDialog).Not.ToBeVisibleAsync();

            await Expect(habitCard).ToContainTextAsync("Coach — Evening Walk");
            lock (stubLock)
            {
                Assert.IsTrue(
                    stubShares.Any(s => s.Email == collabEmail && s.Role == "writer"),
                    "Expected new custom habit Google calendar to be shared with collaborator email."
                );
            }

            // 4. Confirm standalone habit block -> verify chip & outbound Google stub write
            var startUtc = DateTimeOffset.UtcNow.Date.AddHours(18);
            var blockResp = await ownerApi.PostAsJsonAsync(
                "/api/schedule/blocks",
                new CreateOrUpdateBlockRequest(
                    "Evening Walk",
                    startUtc,
                    startUtc.AddMinutes(30),
                    HabitId: createdHabit.Id
                )
            );
            blockResp.EnsureSuccessStatusCode();
            var block = (await blockResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;
            var confirmResp = await ownerApi.PostAsJsonAsync(
                "/api/schedule/confirm",
                new ConfirmScheduleBlocksRequest(BlockIds: [block.Id], SyncToGoogleCalendar: true)
            );
            confirmResp.EnsureSuccessStatusCode();

            await Page.GotoAsync($"{baseUrl}/schedule?date={block.LocalDate:yyyy-MM-dd}");
            await Expect(Page.GetByTestId("block-target-calendar-chip").First)
                .ToContainTextAsync("Coach — Evening Walk");
            lock (stubLock)
            {
                Assert.IsTrue(
                    stubEvents.TryGetValue("custom-hab-e2e-1", out var evts)
                        && evts.Values.Contains("Evening Walk"),
                    "Expected confirmed standalone habit block to be written to custom-hab-e2e-1."
                );
            }

            // Collaborator habit remains isolated
            var collabHabit = (
                await collabApi.GetFromJsonAsync<HabitDto>($"/api/habits/{createdHabit.Id}")
            )!;
            Assert.IsNull(collabHabit.TargetCalendarId);

            // 5. Verify 360px mobile overflow check on Habit Dialog Step 4 (Dark & Light)
            await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
            await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
            await Page.GotoAsync($"{baseUrl}/goals");
            await Page.SetViewportSizeAsync(360, 800);
            await Page.Locator(".mat-mdc-tab", new() { HasText = "Habits" }).ClickAsync();
            await Page.Locator("mat-card.item-card", new() { HasText = "Evening Walk" })
                .Locator("button[aria-label='Edit habit']")
                .ClickAsync();
            await Expect(habitDialog).ToBeVisibleAsync();
            await habitDialog
                .Locator(".mat-step-header", new() { HasText = "Schedule" })
                .ClickAsync();
            await habitDialog.GetByTestId("habit-toggle-create-calendar-btn").ClickAsync();
            await Expect(habitDialog.GetByTestId("habit-create-calendar-panel")).ToBeVisibleAsync();
            await Page.WaitForTimeoutAsync(250);
            await CaptureVisualQaAsync("habit-cal-step4-360-dark", fullPage: false);

            var mobileGeom = await Page.EvaluateAsync<JsonElement>(
                @"() => {
                    const iconBtns = Array.from(document.querySelectorAll('app-habit-dialog button.mat-mdc-icon-button'))
                        .filter(el => el.offsetParent !== null)
                        .map(el => {
                            const r = el.getBoundingClientRect();
                            return { aria: el.getAttribute('aria-label'), w: r.width, h: r.height, diff: Math.abs(r.width - r.height) };
                        });
                    return {
                        overflow: document.documentElement.scrollWidth > window.innerWidth + 1,
                        ovalBtns: iconBtns.filter(b => b.diff > 1.5),
                    };
                }"
            );
            Assert.IsFalse(mobileGeom.GetProperty("overflow").GetBoolean());
            Assert.AreEqual(0, mobileGeom.GetProperty("ovalBtns").GetArrayLength());
        }
        finally
        {
            await stubCts.CancelAsync();
            googleListener.Stop();
            try
            {
                await stubTask;
            }
            catch
            {
                // Expected on listener shutdown
            }
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task GoogleCalendarSyncFailure_ShowsWarningAndReconnectInPlaceRestoresSync()
    {
        var stubLock = new object();
        var failTokenRefresh = false;
        var includeDeletedEvent = true;
        var coachCalId = "coach-reconnect-e2e";
        var syncedEvents = new Dictionary<string, string>(StringComparer.Ordinal);
        var evtSeq = 0;

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var nowDenver = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, denverTz);
        var today = DateOnly.FromDateTime(nowDenver.DateTime);
        var extStartUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(14, 0), denverTz);
        var extEndUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(15, 0), denverTz);
        var blockStartUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(16, 0), denverTz);
        var blockEndUtc = blockStartUtc.AddMinutes(30);

        using var googleListener = new TcpListener(IPAddress.Loopback, 0);
        googleListener.Start();
        var googlePort = ((IPEndPoint)googleListener.LocalEndpoint).Port;
        var googleBase = $"http://127.0.0.1:{googlePort}";
        using var stubCts = new CancellationTokenSource();

        var stubTask = ServeGoogleStubLoopAsync(
            googleListener,
            (method, pathAndQuery, body) =>
            {
                var path = pathAndQuery.Split('?')[0];
                if (method == "POST" && path == "/token")
                {
                    lock (stubLock)
                    {
                        var isRefresh = body.Contains(
                            "grant_type=refresh_token",
                            StringComparison.Ordinal
                        );
                        if (isRefresh && failTokenRefresh)
                        {
                            return (
                                400,
                                """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}"""
                            );
                        }

                        var isReconnect = body.Contains(
                            "code=reconnected-code",
                            StringComparison.Ordinal
                        );
                        return (
                            200,
                            JsonSerializer.Serialize(
                                new
                                {
                                    access_token = isReconnect
                                        ? "e2e-reconnected-access"
                                        : "e2e-initial-access",
                                    refresh_token = isReconnect
                                        ? "e2e-reconnected-refresh"
                                        : "e2e-initial-refresh",
                                    expires_in = isReconnect ? 3600 : 60,
                                }
                            )
                        );
                    }
                }

                if (method == "GET" && path == "/calendar/v3/users/me/calendarList")
                {
                    var items = new object[]
                    {
                        new
                        {
                            id = "primary",
                            summary = "Personal",
                            primary = true,
                            accessRole = "owner",
                        },
                        new
                        {
                            id = coachCalId,
                            summary = "Coach",
                            primary = false,
                            accessRole = "owner",
                        },
                    };
                    return (200, JsonSerializer.Serialize(new { items }));
                }

                var parts = path.Split('/');
                if (
                    method == "GET"
                    && parts.Length == 6
                    && parts[3] == "calendars"
                    && parts[5] == "events"
                )
                {
                    var calId = Uri.UnescapeDataString(parts[4]);
                    lock (stubLock)
                    {
                        if (calId == "primary")
                        {
                            if (!includeDeletedEvent)
                            {
                                return (200, """{"items":[]}""");
                            }

                            var items = new[]
                            {
                                new
                                {
                                    id = "google-evt-to-delete",
                                    summary = "Deleted Google Event",
                                    status = "confirmed",
                                    start = new
                                    {
                                        dateTime = extStartUtc.UtcDateTime.ToString("O"),
                                        timeZone = "UTC",
                                    },
                                    end = new
                                    {
                                        dateTime = extEndUtc.UtcDateTime.ToString("O"),
                                        timeZone = "UTC",
                                    },
                                },
                            };
                            return (200, JsonSerializer.Serialize(new { items }));
                        }

                        if (calId == coachCalId)
                        {
                            var items = syncedEvents
                                .Select(kvp => new
                                {
                                    id = kvp.Key,
                                    summary = kvp.Value,
                                    status = "confirmed",
                                    start = new
                                    {
                                        dateTime = blockStartUtc.UtcDateTime.ToString("O"),
                                        timeZone = "UTC",
                                    },
                                    end = new
                                    {
                                        dateTime = blockEndUtc.UtcDateTime.ToString("O"),
                                        timeZone = "UTC",
                                    },
                                })
                                .ToArray();
                            return (200, JsonSerializer.Serialize(new { items }));
                        }
                    }

                    return (200, """{"items":[]}""");
                }

                if (
                    method == "POST"
                    && parts.Length == 6
                    && parts[3] == "calendars"
                    && parts[5] == "events"
                )
                {
                    using var doc = JsonDocument.Parse(body);
                    var summary = doc.RootElement.GetProperty("summary").GetString() ?? "Block";
                    lock (stubLock)
                    {
                        var id = $"coach-evt-{++evtSeq}";
                        syncedEvents[id] = summary;
                        return (200, JsonSerializer.Serialize(new { id, summary }));
                    }
                }

                if (
                    method == "PUT"
                    && parts.Length == 7
                    && parts[3] == "calendars"
                    && parts[5] == "events"
                )
                {
                    var evtId = Uri.UnescapeDataString(parts[6]);
                    using var doc = JsonDocument.Parse(body);
                    var summary = doc.RootElement.GetProperty("summary").GetString() ?? "Block";
                    lock (stubLock)
                    {
                        syncedEvents[evtId] = summary;
                        return (200, JsonSerializer.Serialize(new { id = evtId, summary }));
                    }
                }

                return (404, """{"error":"not_found"}""");
            },
            stubCts.Token
        );

        await using var isolatedServer = await PlaywrightServerFixture.StartAsync([
            "--GoogleCalendar:ClientId=e2e-google-client-id",
            "--GoogleCalendar:ClientSecret=e2e-google-client-secret",
            $"--GoogleCalendar:TokenEndpoint={googleBase}/token",
            $"--GoogleCalendar:CalendarApiBaseUrl={googleBase}/calendar/v3",
        ]);
        var baseUrl = isolatedServer.ServerUrl;

        await using var ctx = await Browser.NewContextAsync(
            new BrowserNewContextOptions
            {
                TimezoneId = "America/Denver",
                ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
            }
        );
        ctx.SetDefaultTimeout(IsInteractiveDebugSession ? 0 : DefaultActionTimeoutMs);
        ctx.SetDefaultNavigationTimeout(IsInteractiveDebugSession ? 0 : DefaultNavigationTimeoutMs);
        var page = await ctx.NewPageAsync();

        try
        {
            var username = $"reconn_{Guid.NewGuid():N}"[..12];
            var email = $"{username}@example.com";
            const string password = "AppSecret123!";

            await page.GotoAsync($"{baseUrl}/login");
            await page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();
            var registerForm = page.Locator("form[aria-label='Create account form']");
            await registerForm.Locator("input[formcontrolname='username']").FillAsync(username);
            await registerForm.Locator("input[formcontrolname='email']").FillAsync(email);
            await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
            await registerForm
                .Locator("input[formcontrolname='confirmPassword']")
                .FillAsync(password);
            await registerForm.Locator("button[type='submit']").ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex(".*/today.*"), new() { Timeout = 15000 });

            using var apiHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var ownerApi = new HttpClient(apiHandler) { BaseAddress = new Uri(baseUrl) };
            var loginResp = await ownerApi.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(email, password)
            );
            loginResp.EnsureSuccessStatusCode();
            var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>())!;
            ownerApi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                auth.Token
            );

            await ownerApi.PutAsJsonAsync(
                "/api/preferences",
                new UpdateCoachPreferencesRequest(TimeZoneId: "America/Denver")
            );

            var start = (
                await (
                    await ownerApi.PostAsJsonAsync("/api/calendar/google/start", new { })
                ).Content.ReadFromJsonAsync<GoogleOAuthStartResponse>()
            )!;
            var startQuery = new Uri(start.AuthorizationUrl!).Query;
            var state = Uri.UnescapeDataString(
                startQuery.TrimStart('?').Split('&').First(p => p.StartsWith("state="))[
                    "state=".Length..
                ]
            );
            var cb = await ownerApi.GetAsync(
                $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=initial-code"
            );
            Assert.AreEqual(HttpStatusCode.Redirect, cb.StatusCode);

            var habit = (
                await (
                    await ownerApi.PostAsJsonAsync(
                        "/api/habits",
                        new UpsertHabitRequest(Title: "Evening Review", EstimatedMinutes: 30)
                    )
                ).Content.ReadFromJsonAsync<HabitDto>()
            )!;
            var block = (
                await (
                    await ownerApi.PostAsJsonAsync(
                        "/api/schedule/blocks",
                        new CreateOrUpdateBlockRequest(
                            "Evening Review",
                            blockStartUtc,
                            blockEndUtc,
                            HabitId: habit.Id
                        )
                    )
                ).Content.ReadFromJsonAsync<ScheduledBlockDto>()
            )!;
            var confirmResp = await ownerApi.PostAsJsonAsync(
                "/api/schedule/confirm",
                new ConfirmScheduleBlocksRequest(BlockIds: [block.Id], SyncToGoogleCalendar: true)
            );
            confirmResp.EnsureSuccessStatusCode();

            await page.GotoAsync($"{baseUrl}/schedule");
            await Expect(page.Locator("body")).ToContainTextAsync("Deleted Google Event");
            await Expect(page.GetByTestId($"schedule-block-{block.Id}"))
                .ToContainTextAsync("Synced");

            // Simulate expired token + deleted Google event on Google's side
            lock (stubLock)
            {
                failTokenRefresh = true;
                includeDeletedEvent = false;
            }

            await page.RunAndWaitForResponseAsync(
                async () => await page.GetByTestId("sync-calendars-btn").ClickAsync(),
                r => r.Url.Contains("/api/calendar/sync") && r.Status == 200
            );

            var snackbar = page.Locator(".mat-mdc-snack-bar-container");
            await Expect(snackbar).ToContainTextAsync("invalid_grant");
            await Expect(page.Locator("body")).ToContainTextAsync("Deleted Google Event");

            await snackbar.Locator("button", new() { HasText = "Settings" }).ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex(".*/settings\\?tab=calendar.*"));

            await Expect(page.GetByTestId("google-connection-status-badge"))
                .ToContainTextAsync("Needs attention");
            await Expect(page.GetByTestId("google-sync-error")).ToContainTextAsync("invalid_grant");
            await Expect(page.GetByTestId("reconnect-google-calendar-btn")).ToBeVisibleAsync();

            await page.WaitForTimeoutAsync(150);
            await CaptureVisualQaAsync("cal-settings-error-1440-light", targetPage: page);

            async Task AssertSettingsGeometryAsync(string stage)
            {
                var geom = await page.EvaluateAsync<JsonElement>(
                    @"() => {
                        const overflow = document.documentElement.scrollWidth > window.innerWidth + 1;
                        const iconBtns = Array.from(document.querySelectorAll('app-calendar-settings-panel button.mat-mdc-icon-button'))
                            .filter(el => el.offsetParent !== null)
                            .map(el => {
                                const r = el.getBoundingClientRect();
                                return { aria: el.getAttribute('aria-label'), w: r.width, h: r.height, diff: Math.abs(r.width - r.height) };
                            });
                        const reconnect = document.querySelector('[data-testid=""reconnect-google-calendar-btn""]');
                        const rect = reconnect ? reconnect.getBoundingClientRect() : null;
                        return {
                            overflow,
                            ovalBtns: iconBtns.filter(b => b.diff > 1.5),
                            reconnectVisible: !!rect && rect.width > 0 && rect.height > 0,
                        };
                    }"
                );
                Assert.IsFalse(
                    geom.GetProperty("overflow").GetBoolean(),
                    $"Overflowed horizontally at {stage}."
                );
                Assert.AreEqual(
                    0,
                    geom.GetProperty("ovalBtns").GetArrayLength(),
                    $"Non-square icon buttons at {stage}: {geom.GetProperty("ovalBtns")}"
                );
                Assert.IsTrue(
                    geom.GetProperty("reconnectVisible").GetBoolean(),
                    $"Reconnect button missing/collapsed at {stage}."
                );
            }

            await AssertSettingsGeometryAsync("1440-light");

            // Dark theme + 360px mobile QA
            await page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
            await page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
            await page.WaitForTimeoutAsync(150);
            await CaptureVisualQaAsync("cal-settings-error-1440-dark", targetPage: page);
            await AssertSettingsGeometryAsync("1440-dark");

            await page.SetViewportSizeAsync(360, 800);
            await page.WaitForTimeoutAsync(200);
            await CaptureVisualQaAsync("cal-settings-error-360-dark", targetPage: page);
            await AssertSettingsGeometryAsync("360-dark");

            await page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
            await page.Locator("button[role='menuitem']", new() { HasText = "Light" }).ClickAsync();
            await page.WaitForTimeoutAsync(150);
            await CaptureVisualQaAsync("cal-settings-error-360-light", targetPage: page);
            await AssertSettingsGeometryAsync("360-light");

            await page.SetViewportSizeAsync(1440, 900);

            // Restore stub token exchange and intercept browser redirect to Google OAuth
            lock (stubLock)
            {
                failTokenRefresh = false;
            }

            await page.RouteAsync(
                "https://accounts.google.com/o/oauth2/v2/auth**",
                async route =>
                {
                    var query = new Uri(route.Request.Url).Query.TrimStart('?').Split('&');
                    string ReadParam(string name) =>
                        Uri.UnescapeDataString(
                            query
                                .FirstOrDefault(p =>
                                    p.StartsWith($"{name}=", StringComparison.Ordinal)
                                )
                                ?.Substring(name.Length + 1)
                                ?? string.Empty
                        );

                    var redirectUri = ReadParam("redirect_uri");
                    var oauthState = ReadParam("state");
                    var callbackUrl =
                        $"{redirectUri}?state={Uri.EscapeDataString(oauthState)}&code=reconnected-code";

                    await route.FulfillAsync(
                        new RouteFulfillOptions
                        {
                            Status = 200,
                            ContentType = "text/html",
                            Body =
                                $"<html><body><script>window.location.replace({JsonSerializer.Serialize(callbackUrl)});</script></body></html>",
                        }
                    );
                }
            );

            await page.GetByTestId("reconnect-google-calendar-btn").ClickAsync();
            await Expect(page)
                .ToHaveURLAsync(
                    new Regex(".*/settings\\?tab=calendar&connected=true.*"),
                    new() { Timeout = 15000 }
                );

            await Expect(page.GetByTestId("google-connection-status-badge"))
                .ToContainTextAsync("Connected");
            await Expect(page.GetByTestId("google-sync-error")).ToHaveCountAsync(0);

            // Verify Schedule no longer shows the deleted Google event and preserved Synced block
            await page.GotoAsync($"{baseUrl}/schedule");
            await Expect(page.Locator("body")).Not.ToContainTextAsync("Deleted Google Event");
            await Expect(page.GetByTestId($"schedule-block-{block.Id}"))
                .ToContainTextAsync("Synced");
        }
        finally
        {
            try
            {
                await page.UnrouteAllAsync();
            }
            catch
            {
                // Best-effort cleanup
            }
            await stubCts.CancelAsync();
            googleListener.Stop();
            try
            {
                await stubTask;
            }
            catch
            {
                // Expected on listener shutdown
            }
        }
    }

    private static async Task ServeGoogleStubLoopAsync(
        TcpListener listener,
        Func<string, string, string, (int StatusCode, string JsonBody)> handleRequest,
        CancellationToken cancellationToken
    )
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(
                async () =>
                {
                    using (client)
                    {
                        await using var stream = client.GetStream();
                        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                        var requestLine = await reader.ReadLineAsync(cancellationToken);
                        if (string.IsNullOrEmpty(requestLine))
                        {
                            return;
                        }
                        var parts = requestLine.Split(' ');
                        var method = parts.Length > 0 ? parts[0] : "GET";
                        var target = parts.Length > 1 ? parts[1] : "/";

                        var contentLength = 0;
                        string? header;
                        while (
                            !string.IsNullOrEmpty(
                                header = await reader.ReadLineAsync(cancellationToken)
                            )
                        )
                        {
                            if (
                                header.StartsWith(
                                    "Content-Length:",
                                    StringComparison.OrdinalIgnoreCase
                                )
                                && int.TryParse(
                                    header["Content-Length:".Length..].Trim(),
                                    out var len
                                )
                            )
                            {
                                contentLength = len;
                            }
                        }

                        var body = string.Empty;
                        if (contentLength > 0)
                        {
                            var chars = new char[contentLength];
                            var read = 0;
                            while (read < contentLength)
                            {
                                var n = await reader.ReadAsync(
                                    chars.AsMemory(read, contentLength - read),
                                    cancellationToken
                                );
                                if (n == 0)
                                {
                                    break;
                                }
                                read += n;
                            }
                            body = new string(chars, 0, read);
                        }

                        var (statusCode, jsonBody) = handleRequest(method, target, body);
                        var statusText = statusCode switch
                        {
                            200 => "OK",
                            204 => "No Content",
                            400 => "Bad Request",
                            404 => "Not Found",
                            _ => "OK",
                        };
                        var bodyBytes = Encoding.UTF8.GetBytes(jsonBody);
                        var responseHeaders =
                            $"HTTP/1.1 {statusCode} {statusText}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                        var headerBytes = Encoding.ASCII.GetBytes(responseHeaders);
                        await stream.WriteAsync(headerBytes, cancellationToken);
                        if (bodyBytes.Length > 0)
                        {
                            await stream.WriteAsync(bodyBytes, cancellationToken);
                        }
                        await stream.FlushAsync(cancellationToken);
                    }
                },
                CancellationToken.None
            );
        }
    }

    private static async Task ServeIcsLoopAsync(
        TcpListener listener,
        Func<string> getPayload,
        CancellationToken cancellationToken
    )
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(
                async () =>
                {
                    using (client)
                    {
                        await using var stream = client.GetStream();
                        var buf = new byte[4096];
                        _ = await stream.ReadAsync(buf, cancellationToken);
                        var bodyBytes = Encoding.UTF8.GetBytes(getPayload());
                        var headers =
                            $"HTTP/1.1 200 OK\r\nContent-Type: text/calendar; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                        var headerBytes = Encoding.ASCII.GetBytes(headers);
                        await stream.WriteAsync(headerBytes, cancellationToken);
                        await stream.WriteAsync(bodyBytes, cancellationToken);
                        await stream.FlushAsync(cancellationToken);
                    }
                },
                CancellationToken.None
            );
        }
    }
}
