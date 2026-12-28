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
            await page.Locator("button.view-pill", new() { HasText = "7 Days" }).ClickAsync();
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
            async () =>
                await Page.Locator("button.view-pill", new() { HasText = "7 Days" }).ClickAsync(),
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

        // Mobile 360x800: zero document horizontal overflow + synchronized horizontal scroll & sticky left axis
        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            mobileOverflow,
            "Schedule time grid overflowed page horizontally at 360x800."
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
