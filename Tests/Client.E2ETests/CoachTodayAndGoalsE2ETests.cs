using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class CoachTodayAndGoalsE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task GoalsHabitsRoutinesTodayWorkflows_WorkEndToEndAndRenderCleanly()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        // Wait for Today Hub to sync browser timezone and resolve user's local date
        var token = await Page.EvaluateAsync<string?>("() => localStorage.getItem('coach-token')");
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));
        using var apiClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );
        await Expect(Page.Locator("h1")).ToContainTextAsync("Today");
        var initialTodayJson = await apiClient.GetFromJsonAsync<JsonElement>("/api/today");
        var localToday = DateOnly.Parse(initialTodayJson.GetProperty("localDate").GetString()!);

        // 1. Navigate to Goals & Routines workspace and create a Goal + Milestone
        await Page.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals, Habits & Routines");

        await Page.GetByTestId("create-goal-btn").ClickAsync();
        var goalDialog = Page.Locator("app-goal-dialog");
        await Expect(goalDialog).ToBeVisibleAsync();
        await goalDialog
            .Locator("input[formcontrolname='title']")
            .FillAsync("Run Half Marathon Comfortably");
        await goalDialog.GetByTestId("goal-toggle-all-help-btn").ClickAsync();
        await Page.WaitForTimeoutAsync(250);
        await CaptureVisualQaAsync("01b-goal-dialog-desktop-light", fullPage: false);

        await goalDialog.Locator(".mat-step-header", new() { HasText = "Target" }).ClickAsync();
        await goalDialog.Locator("input[formcontrolname='targetValue']").FillAsync("100");
        await goalDialog.Locator("input[formcontrolname='targetUnit']").FillAsync("miles");
        await goalDialog.Locator(".mat-step-header", new() { HasText = "Purpose" }).ClickAsync();
        await goalDialog
            .Locator("textarea[formcontrolname='whyStatement']")
            .FillAsync("Stay energized for long days and weekends");
        await goalDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(goalDialog).Not.ToBeVisibleAsync();

        var goalCard = Page.Locator(
            "mat-card.goal-card",
            new() { HasText = "Run Half Marathon Comfortably" }
        );
        await Expect(goalCard).ToBeVisibleAsync();

        // Add a milestone due today so it surfaces on Today Hub
        await goalCard.Locator("button", new() { HasText = "Milestone" }).ClickAsync();
        var msDialog = Page.Locator("app-milestone-dialog");
        await Expect(msDialog).ToBeVisibleAsync();
        await msDialog
            .Locator("input[formcontrolname='title']")
            .FillAsync("Schedule Saturday 5K pace test");
        await msDialog
            .Locator("input[formcontrolname='dueDate']")
            .FillAsync(localToday.ToString("yyyy-MM-dd"));
        await msDialog.Locator("input[formcontrolname='dueDate']").BlurAsync();
        await msDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(msDialog).Not.ToBeVisibleAsync();
        await Expect(goalCard).ToContainTextAsync("Schedule Saturday 5K pace test");

        // 2. Create a Quantitative habit linked via New Habit button in Goals workspace
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Hydrate Daily");
        await habitDialog.Locator("mat-select[formcontrolname='kind']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Quantitative" }).ClickAsync();
        await habitDialog.Locator("input[formcontrolname='targetValue']").FillAsync("8");
        await habitDialog.Locator("input[formcontrolname='targetUnit']").FillAsync("glasses");
        await habitDialog.GetByTestId("habit-toggle-all-help-btn").ClickAsync();
        await Page.WaitForTimeoutAsync(220);
        await CaptureVisualQaAsync("04-habit-dialog-desktop-light", fullPage: false);

        await habitDialog
            .Locator(".mat-step-header", new() { HasText = "Guardrails" })
            .ClickAsync();
        await habitDialog
            .Locator("input[formcontrolname='minimumViableTitle']")
            .FillAsync("4 glasses before 3pm");
        await habitDialog
            .Locator("textarea[formcontrolname='cueText']")
            .FillAsync("Keep water bottle on desk");

        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // Create a QuitAvoid habit with daily cap
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog
            .Locator("input[formcontrolname='title']")
            .FillAsync("Limit Caffeine Intake");
        await habitDialog.Locator("mat-select[formcontrolname='kind']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Quit / Avoid" }).ClickAsync();
        await habitDialog.Locator("input[formcontrolname='maxAllowedValue']").FillAsync("2");
        await habitDialog.Locator("input[formcontrolname='targetUnit']").FillAsync("cups");
        await habitDialog
            .Locator(".mat-step-header", new() { HasText = "Guardrails" })
            .ClickAsync();
        await habitDialog
            .Locator("textarea[formcontrolname='whyStatement']")
            .FillAsync("Protect deep sleep without crashing at 3pm");
        await habitDialog
            .Locator("textarea[formcontrolname='ifThenPlan']")
            .FillAsync("If craving coffee after 1pm, steep peppermint tea instead.");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // Create a Build habit with Minimum Viable fallback + Routine Stack (started yesterday so yesterday's miss activates Never Miss Twice)
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog
            .Locator("input[formcontrolname='title']")
            .FillAsync("Morning Run & Stretch");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();
        await habitDialog
            .Locator("input[formcontrolname='startDate']")
            .FillAsync(localToday.AddDays(-1).ToString("yyyy-MM-dd"));
        await habitDialog.Locator("input[formcontrolname='startDate']").BlurAsync();
        await CaptureVisualQaAsync("04c-habit-step2-cadence-desktop-light", fullPage: false);
        await habitDialog
            .Locator(".mat-step-header", new() { HasText = "Guardrails" })
            .ClickAsync();
        await habitDialog
            .Locator("input[formcontrolname='minimumViableTitle']")
            .FillAsync("10-min brisk walk");
        await habitDialog
            .Locator("textarea[formcontrolname='cueText']")
            .FillAsync("Right after lacing shoes");
        await habitDialog
            .Locator("textarea[formcontrolname='whyStatement']")
            .FillAsync("Clear head before opening work chat");
        await CaptureVisualQaAsync("04d-habit-step3-guardrails-desktop-light", fullPage: false);
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Schedule" }).ClickAsync();
        await habitDialog.GetByTestId("add-window-btn").ClickAsync();
        await Expect(habitDialog.GetByTestId("window-row-1")).ToBeVisibleAsync();
        await Page.WaitForTimeoutAsync(450);
        await CaptureVisualQaAsync("04e-habit-step4-schedule-desktop-light", fullPage: false);
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // Create an Unscheduled (Daily checkbox) habit via "Does not repeat"
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Take Vitamins");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Does not repeat" }).ClickAsync();
        await Expect(habitDialog.GetByTestId("habit-cadence-preview"))
            .ToContainTextAsync("optional daily checkbox");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // Create enhanced recurrence habits: Every 2 weeks, Monthly on the 21st, Monthly on the 2nd Friday
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Biweekly Laundry");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Custom..." }).ClickAsync();
        await habitDialog.GetByTestId("habit-recurrence-interval-input").FillAsync("2");
        await Expect(habitDialog.GetByTestId("habit-cadence-preview"))
            .ToContainTextAsync("Every 2 weeks");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Pay Monthly Bill");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();
        await habitDialog.Locator("input[formcontrolname='startDate']").FillAsync("2026-12-10");
        await habitDialog.Locator("input[formcontrolname='startDate']").BlurAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Custom..." }).ClickAsync();
        await habitDialog.GetByTestId("habit-recurrence-unit-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasTextRegex = new Regex("^months?$") })
            .ClickAsync();
        await habitDialog.GetByTestId("habit-monthly-pattern-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Monthly on another day..." })
            .ClickAsync();
        await habitDialog.GetByTestId("habit-day-of-month-input").FillAsync("21");
        await Expect(habitDialog.GetByTestId("habit-cadence-preview"))
            .ToContainTextAsync("Monthly on the 21st");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Budget Review");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();
        await habitDialog.Locator("input[formcontrolname='startDate']").FillAsync("2026-12-10");
        await habitDialog.Locator("input[formcontrolname='startDate']").BlurAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Custom..." }).ClickAsync();
        await habitDialog.GetByTestId("habit-recurrence-unit-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasTextRegex = new Regex("^months?$") })
            .ClickAsync();
        await habitDialog.GetByTestId("habit-monthly-pattern-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Monthly on another weekday..." })
            .ClickAsync();
        await habitDialog.GetByTestId("habit-monthly-ordinal-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Second" }).ClickAsync();
        await habitDialog.GetByTestId("habit-monthly-day-type-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Friday" }).ClickAsync();
        await Expect(habitDialog.GetByTestId("habit-cadence-preview"))
            .ToContainTextAsync("Monthly on the 2nd Friday");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // Verify formatted cadence badges appear on Habits tab
        await Page.Locator(".mat-mdc-tab", new() { HasText = "Habits" }).ClickAsync();
        await Expect(Page.Locator("mat-card.item-card", new() { HasText = "Biweekly Laundry" }))
            .ToContainTextAsync("Every 2 weeks");
        await Expect(Page.Locator("mat-card.item-card", new() { HasText = "Pay Monthly Bill" }))
            .ToContainTextAsync("Monthly on the 21st");
        await Expect(Page.Locator("mat-card.item-card", new() { HasText = "Budget Review" }))
            .ToContainTextAsync("Monthly on the 2nd Friday");
        await Expect(Page.Locator("mat-card.item-card", new() { HasText = "Take Vitamins" }))
            .ToContainTextAsync("Unscheduled");

        // Capture /goals in Light mode (Desktop)
        await CaptureVisualQaAsync("02-goals-desktop-light");

        // Switch to Routines tab and create a Routine Stack with Morning Run & Stretch
        await Page.Locator(".mat-mdc-tab", new() { HasText = "Routines" }).ClickAsync();
        await Page.Locator("button", new() { HasText = "New Routine Stack" }).ClickAsync();
        var routineDialog = Page.Locator("app-routine-stack-dialog");
        await Expect(routineDialog).ToBeVisibleAsync();
        await routineDialog.Locator("input[formcontrolname='name']").FillAsync("Morning Launchpad");
        await routineDialog
            .Locator(".add-habit-chip", new() { HasText = "Morning Run & Stretch" })
            .ClickAsync();
        await routineDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(routineDialog).Not.ToBeVisibleAsync();
        await Expect(Page.Locator("body")).ToContainTextAsync("Morning Launchpad");

        // 3. Seed yesterday's Missed log on "Morning Run & Stretch" to exercise Never Miss Twice
        var habitsList = await apiClient.GetFromJsonAsync<JsonElement>("/api/habits");
        string? morningRunId = null;
        foreach (var item in habitsList.EnumerateArray())
        {
            if (item.GetProperty("title").GetString() == "Morning Run & Stretch")
            {
                morningRunId = item.GetProperty("id").GetString();
                break;
            }
        }
        Assert.IsNotNull(morningRunId);

        var yesterday = localToday.AddDays(-1).ToString("yyyy-MM-dd");
        var missedResp = await apiClient.PostAsJsonAsync(
            $"/api/habits/{morningRunId}/logs",
            new { localDate = yesterday, status = "Missed" }
        );
        missedResp.EnsureSuccessStatusCode();

        // 4. Return to Today Hub and verify header cleanup, Yearly Heatmap, Never Miss Twice banner, Routine Stack, and Habits
        await Page.Locator("nav.desktop-nav a[routerlink='/today']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Today");
        await Expect(Page.GetByTestId("new-habit-btn")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("today-timer-btn")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".nmt-section")).ToBeVisibleAsync();
        await Expect(Page.Locator(".nmt-section")).ToContainTextAsync("Morning Run & Stretch");
        await Expect(Page.Locator("body")).ToContainTextAsync("Morning Launchpad");
        await Expect(Page.Locator("body")).ToContainTextAsync("Hydrate Daily");
        await Expect(Page.Locator("body")).ToContainTextAsync("Limit Caffeine Intake");
        await Expect(Page.Locator("body")).ToContainTextAsync("Schedule Saturday 5K pace test");

        var todayHeatmapCard = Page.GetByTestId("today-heatmap-card");
        await Expect(todayHeatmapCard).ToBeVisibleAsync();
        await Expect(Page.Locator(".kpi-strip")).ToHaveCountAsync(0);
        var heatmapBox = await todayHeatmapCard.BoundingBoxAsync();
        var columnsBox = await Page.Locator(".today-columns").BoundingBoxAsync();
        Assert.IsNotNull(heatmapBox);
        Assert.IsNotNull(columnsBox);
        Assert.IsLessThan(
            columnsBox.Y,
            heatmapBox.Y,
            $"Yearly Consistency heatmap (Y={heatmapBox.Y}) should sit above Today columns (Y={columnsBox.Y})."
        );
        await Expect(Page.GetByTestId("today-heatmap-scope-select")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("today-heatmap-year-select")).ToBeVisibleAsync();
        var todayHeatmapCells = todayHeatmapCard.Locator(".heat-cell:not(.is-pad)");
        await Expect(todayHeatmapCells).ToHaveCountAsync(365);

        await Page.GetByTestId("today-heatmap-scope-select").ClickAsync();
        await Expect(
                Page.Locator("mat-option", new() { HasText = "Run Half Marathon Comfortably" })
            )
            .ToBeVisibleAsync();
        var hydrateOption = Page.Locator("mat-option", new() { HasText = "Hydrate Daily" });
        await Expect(hydrateOption).ToBeVisibleAsync();
        await hydrateOption.ClickAsync();
        await Expect(hydrateOption).Not.ToBeVisibleAsync();
        await Expect(todayHeatmapCells).ToHaveCountAsync(365);

        await Page.GetByTestId("today-heatmap-scope-select").ClickAsync();
        var allHabitsOption = Page.Locator("mat-option", new() { HasText = "All Habits & Goals" });
        await Expect(allHabitsOption).ToBeVisibleAsync();
        await allHabitsOption.ClickAsync();
        await Expect(allHabitsOption).Not.ToBeVisibleAsync();
        await Expect(todayHeatmapCells).ToHaveCountAsync(365);

        // Capture populated Today Hub before actions (Desktop Light)
        await CaptureVisualQaAsync("01-today-desktop-light");

        // Exercise interactive check-ins:
        // a) Minimum Viable on Morning Run & Stretch
        var runCard = Page.Locator(
            ".habits-grid app-habit-check-in-card",
            new() { HasText = "Morning Run & Stretch" }
        ).First;
        await runCard.Locator("button", new() { HasText = "Min Viable" }).ClickAsync();
        await Expect(runCard.Locator(".status-pill")).ToContainTextAsync("Min Viable");

        // b) Increment Quantitative habit
        var waterCard = Page.Locator(
            "app-habit-check-in-card",
            new() { HasText = "Hydrate Daily" }
        );
        await waterCard.Locator("button", new() { HasText = "+1" }).First.ClickAsync();
        await Expect(waterCard).ToContainTextAsync("1");

        // c) Open Slip log dialog on Limit Caffeine Intake
        var caffeineCard = Page.Locator(
            "app-habit-check-in-card",
            new() { HasText = "Limit Caffeine Intake" }
        );
        await caffeineCard.Locator("button", new() { HasText = "Slip" }).ClickAsync();
        var slipDialog = Page.Locator("app-slip-log-dialog");
        await Expect(slipDialog).ToBeVisibleAsync();
        await slipDialog.Locator(".reason-chip", new() { HasText = "Too tired" }).ClickAsync();
        await slipDialog
            .Locator("textarea[formcontrolname='note']")
            .FillAsync("Long deploy afternoon");
        await slipDialog.Locator("button", new() { HasText = "Save Slip Log" }).ClickAsync();
        await Expect(slipDialog).Not.ToBeVisibleAsync();
        await Expect(caffeineCard.Locator(".status-pill")).ToContainTextAsync("Slipped");

        // d) Verify Morning Plan and Evening Reflection cards are removed
        await Expect(Page.Locator("body")).Not.ToContainTextAsync("Morning Plan");
        await Expect(Page.Locator("body")).Not.ToContainTextAsync("Evening Reflection");

        // e) Verify Active Goals card on Today shows the goal, increments numeric progress, and persists across reload
        var todayGoalsCard = Page.GetByTestId("today-goals-card");
        await Expect(todayGoalsCard).ToBeVisibleAsync();
        await Expect(todayGoalsCard).ToContainTextAsync("Run Half Marathon Comfortably");
        var goalIncBtn = todayGoalsCard.Locator("button", new() { HasText = "+1" }).First;
        await goalIncBtn.ClickAsync();
        await Expect(todayGoalsCard).ToContainTextAsync("1 / 100 miles");

        // f) Verify Unscheduled Anytime Habits checkbox persists across reload and can be unchecked
        var anytimeCard = Page.GetByTestId("today-anytime-habits-card");
        await Expect(anytimeCard).ToBeVisibleAsync();
        await Expect(anytimeCard).ToContainTextAsync("Take Vitamins");
        var vitaminCheckbox = anytimeCard.Locator("mat-checkbox input[type='checkbox']").First;
        await vitaminCheckbox.CheckAsync(new() { Force = true });
        await Expect(anytimeCard).ToContainTextAsync("1/1 done");

        await Page.ReloadAsync();
        await Expect(Page.GetByTestId("today-goals-card")).ToContainTextAsync("1 / 100 miles");
        await Expect(Page.GetByTestId("today-anytime-habits-card")).ToContainTextAsync("1/1 done");

        await Page.GetByTestId("today-anytime-habits-card")
            .Locator("mat-checkbox input[type='checkbox']")
            .First.UncheckAsync(new() { Force = true });
        await Expect(Page.GetByTestId("today-anytime-habits-card")).ToContainTextAsync("0/1 done");

        // e) Open Focus Timer dialog from habit card menu, start countdown, verify top-bar pill and screenshot
        var timerHabitCard = Page.Locator(
            "app-habit-check-in-card",
            new() { HasText = "Hydrate Daily" }
        ).First;
        await timerHabitCard
            .Locator("button[aria-label='More options for Hydrate Daily']")
            .ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Focus Timer" })
            .ClickAsync();
        var timerDialog = Page.Locator("app-focus-timer-dialog");
        await Expect(timerDialog).ToBeVisibleAsync();
        await timerDialog.GetByTestId("focus-timer-start-btn").ClickAsync();
        await Page.WaitForTimeoutAsync(220);
        await CaptureVisualQaAsync("05-focus-timer-desktop-light", fullPage: false);
        await Expect(Page.Locator(".active-timer-nav-pill")).ToBeVisibleAsync();
        await timerDialog.Locator("button.close-btn").ClickAsync();
        await Expect(timerDialog).Not.ToBeVisibleAsync();

        // f) Open SOS Rescue dialog and verify guidance + timer + Why
        await Page.GetByTestId("today-sos-btn").ClickAsync();
        var sosDialog = Page.Locator("app-sos-rescue-dialog");
        await Expect(sosDialog).ToBeVisibleAsync();
        await Expect(sosDialog).ToContainTextAsync("Pause");
        await Page.WaitForTimeoutAsync(220);
        await CaptureVisualQaAsync("06-sos-rescue-desktop-light", fullPage: false);
        await sosDialog.Locator("button.close-btn").ClickAsync();
        await Expect(sosDialog).Not.ToBeVisibleAsync();

        // 5. Visit Coach Preferences and save persona update
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Coach Preferences" })
            .ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/settings.*"));
        await Expect(Page.Locator("h1")).ToContainTextAsync("Coach Preferences");
        await Page.Locator("mat-radio-button.persona-card", new() { HasText = "Analytical" })
            .ClickAsync();
        await Page.Locator("button", new() { HasText = "Save Coach Preferences" }).ClickAsync();
        await Expect(Page.Locator(".mat-mdc-snack-bar-container", new() { HasText = "saved" }))
            .ToBeVisibleAsync();
        await CaptureVisualQaAsync("03-settings-desktop-light");

        // 6. Toggle Dark Theme and verify Desktop & Mobile 360x800 visual cleanliness
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
        await Page.Locator("nav.desktop-nav a[routerlink='/today']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Today");
        await CaptureVisualQaAsync("07-today-desktop-dark");

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        var mobileOverflowToday = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(mobileOverflowToday, "Today Hub overflowed horizontally at 360x800.");

        var headerBox = await Page.Locator(".today-header").BoundingBoxAsync();
        var dateNavBox = await Page.GetByTestId("today-date-nav-group").BoundingBoxAsync();
        var sosBtnBox = await Page.GetByTestId("today-sos-btn").BoundingBoxAsync();
        Assert.IsNotNull(headerBox);
        Assert.IsNotNull(dateNavBox);
        Assert.IsNotNull(sosBtnBox);
        Assert.IsLessThanOrEqualTo(
            4.0f,
            Math.Abs(dateNavBox.Width - headerBox.Width),
            $"Mobile date nav group should span full header width ({dateNavBox.Width} vs {headerBox.Width})."
        );
        Assert.IsLessThanOrEqualTo(
            4.0f,
            Math.Abs(sosBtnBox.Width - headerBox.Width),
            $"Mobile SOS Rescue button should span full header width ({sosBtnBox.Width} vs {headerBox.Width})."
        );

        await CaptureVisualQaAsync("08-today-mobile-360-dark");

        // Switch to Light on Mobile and capture /today and /goals
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Light" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        await CaptureVisualQaAsync("09-today-mobile-360-light");

        await Page.Locator("nav.mobile-bottom-nav a[routerlink='/goals']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals");
        var mobileOverflowGoals = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(mobileOverflowGoals, "Goals workspace overflowed horizontally at 360x800.");

        // Mobile Goals filters start collapsed into a toggle button and expand cleanly on tap
        var goalsFilterDrawer = Page.GetByTestId("goals-filter-chips-drawer");
        var goalsFilterToggle = Page.GetByTestId("goals-filters-toggle-btn");
        await Expect(goalsFilterToggle).ToBeVisibleAsync();
        await Expect(goalsFilterDrawer).Not.ToBeVisibleAsync();
        await goalsFilterToggle.ClickAsync();
        await Expect(goalsFilterDrawer).ToBeVisibleAsync();
        await goalsFilterDrawer.GetByTestId("filter-scope-personal").ClickAsync();
        await Expect(Page.GetByTestId("goals-active-filter-count")).ToContainTextAsync("1");
        await goalsFilterDrawer.GetByTestId("goals-clear-filters-btn").ClickAsync();
        await Expect(Page.GetByTestId("goals-active-filter-count")).ToHaveCountAsync(0);
        await goalsFilterToggle.ClickAsync();
        await Expect(goalsFilterDrawer).Not.ToBeVisibleAsync();

        await CaptureVisualQaAsync("10-goals-mobile-360-light");

        await Page.GetByTestId("create-goal-btn").ClickAsync();
        var mobileGoalDialog = Page.Locator("app-goal-dialog");
        await Expect(mobileGoalDialog).ToBeVisibleAsync();
        await Page.WaitForTimeoutAsync(200);
        var mobileGoalBox = await mobileGoalDialog.BoundingBoxAsync();
        Assert.IsNotNull(mobileGoalBox, "Mobile goal dialog bounding box was null.");
        Assert.IsTrue(
            mobileGoalBox.X >= -1 && mobileGoalBox.X + mobileGoalBox.Width <= 361,
            $"Goal dialog overflowed 360px viewport ({mobileGoalBox.X}..{mobileGoalBox.X + mobileGoalBox.Width})."
        );
        await CaptureVisualQaAsync("01c-goal-dialog-mobile-360", fullPage: false);
        await mobileGoalDialog.Locator("button.close-btn").ClickAsync();
        await Expect(mobileGoalDialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task GoalAndHabitCalendarReminders_ConfigurePersistAndRenderOnMobile()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        await Page.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals, Habits & Routines");

        // 1. Create a Goal with a custom 15m Google Calendar reminder
        await Page.GetByTestId("create-goal-btn").ClickAsync();
        var goalDialog = Page.Locator("app-goal-dialog");
        await Expect(goalDialog).ToBeVisibleAsync();
        await goalDialog.Locator("input[formcontrolname='title']").FillAsync("Marathon Prep");
        await goalDialog.Locator(".mat-step-header", new() { HasText = "Calendars" }).ClickAsync();
        await goalDialog.GetByTestId("goal-calendar-reminder-mode-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Custom reminder" }).ClickAsync();
        await goalDialog.GetByTestId("goal-reminder-preset-15").ClickAsync();
        await Expect(goalDialog.GetByTestId("goal-calendar-reminder-minutes-input"))
            .ToHaveValueAsync("15");
        await goalDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(goalDialog).Not.ToBeVisibleAsync();

        var goalCard = Page.Locator("mat-card.goal-card", new() { HasText = "Marathon Prep" });
        await Expect(goalCard).ToContainTextAsync("Cal: 15m before");

        // Re-open Edit Goal to verify persistence
        await goalCard.Locator("button[aria-label='Edit goal']").ClickAsync();
        await Expect(goalDialog).ToBeVisibleAsync();
        await goalDialog.Locator(".mat-step-header", new() { HasText = "Calendars" }).ClickAsync();
        await Expect(goalDialog.GetByTestId("goal-calendar-reminder-minutes-input"))
            .ToHaveValueAsync("15");
        await goalDialog.Locator("button.close-btn").ClickAsync();
        await Expect(goalDialog).Not.ToBeVisibleAsync();

        // 2. Create a linked Habit, verify Inherit shows Goal's 15 min before, override with 0 min (At start)
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Long Tempo Run");
        await habitDialog
            .Locator("mat-select[formcontrolname='goalId']")
            .ClickAsync(new() { Force = true });
        await Page.Locator("mat-option", new() { HasText = "Marathon Prep" }).ClickAsync();
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Schedule" }).ClickAsync();
        await habitDialog.GetByTestId("habit-calendar-reminder-mode-select").ClickAsync();
        await Expect(Page.Locator("mat-option", new() { HasText = "15 min before" }))
            .ToBeVisibleAsync();
        await Page.Locator("mat-option", new() { HasText = "Custom reminder" }).ClickAsync();
        await habitDialog.GetByTestId("habit-reminder-preset-0").ClickAsync();
        await Expect(habitDialog.GetByTestId("habit-calendar-reminder-minutes-input"))
            .ToHaveValueAsync("0");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        await Page.Locator(".mat-mdc-tab", new() { HasText = "Habits" }).ClickAsync();
        var habitCard = Page.Locator("mat-card.item-card", new() { HasText = "Long Tempo Run" });
        await Expect(habitCard).ToContainTextAsync("Cal: at start");

        // Edit habit to No reminder
        await habitCard.Locator("button[aria-label='Edit habit']").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Schedule" }).ClickAsync();
        await habitDialog.GetByTestId("habit-calendar-reminder-mode-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "No reminder" }).ClickAsync();
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();
        await Expect(habitCard).ToContainTextAsync("No cal reminder");

        // 3. Verify 360px mobile viewport layout on Step 4 of Goal and Habit dialogs
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GetByTestId("create-goal-btn").ClickAsync();
        await Expect(goalDialog).ToBeVisibleAsync();
        await goalDialog.Locator(".mat-step-header", new() { HasText = "Calendars" }).ClickAsync();
        await goalDialog.GetByTestId("goal-calendar-reminder-mode-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Custom reminder" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        var goalOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(goalOverflow, "Goal dialog overflowed horizontally at 360px.");
        await goalDialog.Locator("button.close-btn").ClickAsync();
        await Expect(goalDialog).Not.ToBeVisibleAsync();

        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Schedule" }).ClickAsync();
        await habitDialog.GetByTestId("habit-calendar-reminder-mode-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Custom reminder" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        var habitOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(habitOverflow, "Habit dialog overflowed horizontally at 360px.");
        await habitDialog.Locator("button.close-btn").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task HabitRecurrence_GoogleCalendarPresetsFourthAndLastAndCustom_PersistAndFitMobile()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        await Page.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals, Habits & Routines");

        await Page.GetByTestId("create-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Weekday Focus");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();

        var startDateInput = habitDialog.Locator("input[formcontrolname='startDate']");

        // 1. Anchor 2026-02-24 (4th & last Tuesday of Feb 2026) -> BOTH fourth & last appear
        await startDateInput.FillAsync("2026-02-24");
        await startDateInput.BlurAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Option, new() { Name = "Does not repeat" }))
            .ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Option, new() { Name = "Daily" })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Option, new() { Name = "Weekly on Tuesday" }))
            .ToBeVisibleAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the fourth Tuesday" })
            )
            .ToBeVisibleAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the last Tuesday" })
            )
            .ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the 24th" }))
            .ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Option, new() { Name = "Every weekday (Mon - Fri)" }))
            .ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Option, new() { Name = "Custom..." }).ClickAsync();
        await habitDialog.GetByTestId("habit-recurrence-unit-select").ClickAsync();
        await Page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex("^months?$") })
            .ClickAsync();
        await habitDialog.GetByTestId("habit-monthly-pattern-select").ClickAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the fourth Tuesday" })
            )
            .ToBeVisibleAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the last Tuesday" })
            )
            .ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");

        // 2. Anchor 2026-12-22 (4th Tuesday, not last) -> only fourth appears
        await startDateInput.FillAsync("2026-12-22");
        await startDateInput.BlurAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the fourth Tuesday" })
            )
            .ToBeVisibleAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the last Tuesday" })
            )
            .ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");

        // 3. Anchor 2026-12-29 (5th/last Tuesday) -> only last appears, never fourth/fifth
        await startDateInput.FillAsync("2026-12-29");
        await startDateInput.BlurAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { Name = "Monthly on the last Tuesday" })
            )
            .ToBeVisibleAsync();
        await Expect(
                Page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex("fourth|fifth") })
            )
            .ToHaveCountAsync(0);

        await Page.GetByRole(AriaRole.Option, new() { Name = "Every weekday (Mon - Fri)" })
            .ClickAsync();
        await Expect(habitDialog.GetByTestId("habit-cadence-preview"))
            .ToContainTextAsync("Every weekday (Mon - Fri)");
        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // 4. Create Custom habit: Every 2 weeks on Sun & Tue using Sun-Sat pills, verify persistence & 360px mobile layout
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator("input[formcontrolname='title']").FillAsync("Biweekly Reset");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();
        await startDateInput.FillAsync("2026-12-29"); // Tuesday
        await startDateInput.BlurAsync();
        await habitDialog.GetByTestId("habit-cadence-select").ClickAsync();
        await Page.GetByRole(AriaRole.Option, new() { Name = "Custom..." }).ClickAsync();
        await habitDialog.GetByTestId("habit-recurrence-interval-input").FillAsync("2");
        await habitDialog.GetByTestId("habit-recurrence-weekday-0").ClickAsync(); // Sunday

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(mobileOverflow, "Habit dialog Custom recurrence overflowed at 360px.");
        await Page.SetViewportSizeAsync(1280, 800);

        await habitDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        await Page.Locator(".mat-mdc-tab", new() { HasText = "Habits" }).ClickAsync();
        var weekdayCard = Page.Locator("mat-card.item-card", new() { HasText = "Weekday Focus" });
        await Expect(weekdayCard).ToContainTextAsync("Every weekday (Mon - Fri)");
        var biweeklyCard = Page.Locator("mat-card.item-card", new() { HasText = "Biweekly Reset" });
        await Expect(biweeklyCard).ToContainTextAsync("Every 2 weeks on Tue, Sun");

        // Re-open Edit Habit and verify Custom panel opens with persisted interval & Sun/Tue pills
        await biweeklyCard.Locator("button[aria-label='Edit habit']").ClickAsync();
        await Expect(habitDialog).ToBeVisibleAsync();
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Cadence" }).ClickAsync();
        await Expect(habitDialog.GetByTestId("habit-recurrence-custom-panel")).ToBeVisibleAsync();
        await Expect(habitDialog.GetByTestId("habit-recurrence-interval-input"))
            .ToHaveValueAsync("2");
        await Expect(habitDialog.GetByTestId("habit-recurrence-weekday-0").Locator("button"))
            .ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(habitDialog.GetByTestId("habit-recurrence-weekday-2").Locator("button"))
            .ToHaveAttributeAsync("aria-pressed", "true");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task OnboardingWizard_QuantitativeInProgress_BackfillAndCommandPaletteWorkEndToEnd()
    {
        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        // 1. Fresh empty account displays the 60s onboarding setup card on /today
        var onboarding = Page.GetByTestId("today-onboarding-card");
        await Expect(onboarding).ToBeVisibleAsync();
        await onboarding.GetByTestId("onboarding-step1-next").ClickAsync();
        await onboarding.GetByTestId("onboarding-template-water").ClickAsync();
        await onboarding.GetByTestId("onboarding-step2-next").ClickAsync();
        await onboarding.GetByTestId("onboarding-finish-btn").ClickAsync();
        await Expect(onboarding).Not.ToBeVisibleAsync();

        // 2. Quantitative InProgress + custom "Set" + -1 + tap-to-undo + quick timer
        var waterCard = Page.Locator(
            "app-habit-check-in-card",
            new() { HasText = "Drink 64 oz Water" }
        );
        await Expect(waterCard).ToBeVisibleAsync();
        await waterCard.Locator("button", new() { HasText = "+8" }).ClickAsync();
        await Expect(waterCard.Locator(".status-pill")).ToContainTextAsync("In Progress");
        await Expect(waterCard.GetByTestId("habit-quant-progress")).ToBeVisibleAsync();

        await waterCard.GetByTestId("habit-custom-value-btn").ClickAsync();
        await waterCard.GetByTestId("habit-custom-value-input").FillAsync("24");
        await waterCard.GetByTestId("habit-custom-value-save").ClickAsync();
        await Expect(waterCard).ToContainTextAsync("24");

        await waterCard.GetByTestId("habit-dec-btn").ClickAsync();
        await Expect(waterCard).ToContainTextAsync("23");

        var walkCard = Page.Locator("app-habit-check-in-card", new() { HasText = "Morning Walk" });
        await Expect(walkCard).ToBeVisibleAsync();
        await walkCard.Locator("button.action-full").ClickAsync();
        await Expect(walkCard.Locator(".status-pill")).ToContainTextAsync("Done");
        // Tap active Done again to undo/clear today's log
        await walkCard.Locator("button.action-full").ClickAsync();
        await Expect(walkCard.Locator(".status-pill")).ToContainTextAsync("Pending");

        // Quick timer button on habit card & global top-bar timer button
        await walkCard.GetByTestId("habit-quick-timer-btn").ClickAsync();
        await Expect(Page.Locator("app-focus-timer-dialog")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator("app-focus-timer-dialog")).ToHaveCountAsync(0);

        await Page.GetByTestId("shell-timer-btn").ClickAsync();
        await Expect(Page.Locator("app-focus-timer-dialog")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator("app-focus-timer-dialog")).ToHaveCountAsync(0);

        // 3. Seed an active numeric Goal via API and test Goal custom Set on Today
        var token = await Page.EvaluateAsync<string?>("() => localStorage.getItem('coach-token')");
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));
        using var apiClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );
        var goalResp = await apiClient.PostAsJsonAsync(
            "/api/goals",
            new
            {
                title = "Run 50 Miles",
                targetValue = 50,
                targetUnit = "miles",
                currentValue = 5,
            }
        );
        goalResp.EnsureSuccessStatusCode();
        var goalDto = await goalResp.Content.ReadFromJsonAsync<JsonElement>();
        var goalId = goalDto.GetProperty("id").GetString()!;

        await Page.ReloadAsync();
        await Page.GetByTestId($"today-goal-custom-btn-{goalId}").ClickAsync();
        await Page.GetByTestId($"today-goal-custom-input-{goalId}").FillAsync("20");
        await Page.GetByTestId($"today-goal-custom-save-{goalId}").ClickAsync();
        await Expect(Page.GetByTestId("today-goals-card")).ToContainTextAsync("20");

        // 4. Bottom heatmap click backfills date and displays context banner
        await Page.GetByTestId("today-heatmap-card")
            .Locator("button.heat-cell.is-clickable")
            .First.ClickAsync();
        await Expect(Page.GetByTestId("today-date-context-banner")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("today-date-context-banner"))
            .ToContainTextAsync("Backfilling");
        await Page.GetByTestId("today-banner-reset-btn").ClickAsync();
        await Expect(Page.GetByTestId("today-date-context-banner")).ToHaveCountAsync(0);

        // 5. Ctrl+K command palette: done verb quick-log + goal highlight navigation + Areas tab hides filter bar
        await Page.Keyboard.PressAsync("Control+k");
        var searchDialog = Page.GetByTestId("global-search-dialog");
        var searchInput = Page.GetByTestId("global-search-input");
        await Expect(searchDialog).ToBeVisibleAsync();
        await Expect(searchInput).ToBeVisibleAsync();
        await searchInput.FillAsync("done Morning Walk");
        await Page.GetByTestId("palette-log-done").First.ClickAsync();
        await Expect(searchDialog).Not.ToBeVisibleAsync();
        await Expect(walkCard.Locator(".status-pill")).ToContainTextAsync("Done");

        await Page.Keyboard.PressAsync("Control+k");
        await Expect(searchDialog).ToBeVisibleAsync();
        await searchInput.FillAsync("Run 50 Miles");
        await Page.GetByTestId("global-search-hit").First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($@"/goals\?highlight={goalId}"));
        await Expect(Page.Locator("mat-card.goal-card.is-highlighted")).ToBeVisibleAsync();

        await Page.Locator(".mat-mdc-tab", new() { HasText = "Areas" }).ClickAsync();
        await Expect(Page.GetByTestId("goals-filter-bar")).ToHaveCountAsync(0);
    }
}
