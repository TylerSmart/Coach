using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using App.API.Mcp;
using App.Core.Ai;
using App.Core.Analytics;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Notifications;
using App.Core.Scheduling;
using App.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class CoachAnalyticsAndExportIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;
    private HttpClient _otherUserClient = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _client = _factory.CreateClient();
        _otherUserClient = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _otherUserClient.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task AnalyticsOverview_ProgressiveRampProposal_SafeExport_AndAll16McpToolsWork()
    {
        await RegisterAndAuthorizeAsync(_client, "analytics1@example.com", "anauser1");
        await RegisterAndAuthorizeAsync(_otherUserClient, "analytics2@example.com", "anauser2");

        var todayResp = await _client.GetFromJsonAsync<TodayPlanDto>("/api/today");
        var today = todayResp!.LocalDate;

        // 1. Create a ramp-enabled Quantitative habit started 14 days ago with 100% completion over 14 days
        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Zone-2 Ergometer",
                Kind: HabitKind.Quantitative,
                CadenceType: HabitCadenceType.Daily,
                StartDate: today.AddDays(-14),
                TargetValue: 20m,
                TargetUnit: "minutes",
                MinimumViableTitle: "5 minutes spin",
                PreferredWindowStartLocal: "07:30",
                PreferredWindowEndLocal: "08:30",
                RampEnabled: true,
                RampStepDelta: 5m,
                RampIntervalWeeks: 2,
                RampMaxTarget: 40m
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        for (var i = 0; i <= 14; i++)
        {
            var date = today.AddDays(-i);
            var isSlip = i == 0;
            var logResp = await _client.PostAsJsonAsync(
                $"/api/habits/{habit.Id}/logs",
                new RecordHabitLogRequest(
                    LocalDate: date,
                    Status: isSlip ? HabitLogStatus.Slipped : HabitLogStatus.Full,
                    LoggedValue: isSlip ? 0m : 20m,
                    SlipReasonTags: isSlip ? [CoachSlipReasonTags.TooTired] : null,
                    Note: isSlip
                        ? "=HYPERLINK(\"http://bad.example\",\"inj\")"
                        : $"Steady session {i}"
                )
            );
            Assert.AreEqual(HttpStatusCode.OK, logResp.StatusCode);
        }

        // 2. Analytics overview reflects logs, timeframe-synced heatmap, friction tags, and time-of-day
        var overview = await _client.GetFromJsonAsync<HabitAnalyticsOverviewDto>(
            "/api/analytics/overview?days=30"
        );
        Assert.IsNotNull(overview);
        Assert.AreEqual(1, overview.ActiveHabitsCount);
        Assert.AreEqual(14, overview.TotalCompletions);
        Assert.AreEqual(1, overview.TotalSlips);
        Assert.HasCount(30, overview.Heatmap);
        Assert.IsNull(overview.HeatmapYear);
        Assert.Contains(today.Year, overview.AvailableHeatmapYears);
        Assert.IsTrue(overview.FrictionTags.Any(f => f.Tag == CoachSlipReasonTags.TooTired));

        var overview90 = await _client.GetFromJsonAsync<HabitAnalyticsOverviewDto>(
            "/api/analytics/overview?days=90"
        );
        Assert.IsNotNull(overview90);
        Assert.HasCount(90, overview90.Heatmap);

        var overview365 = await _client.GetFromJsonAsync<HabitAnalyticsOverviewDto>(
            "/api/analytics/overview?days=365"
        );
        Assert.IsNotNull(overview365);
        Assert.HasCount(365, overview365.Heatmap);

        // Selecting a previous calendar year returns Jan 1..Dec 31 for that year and includes historical years
        var prevYear = today.Year - 1;
        var prevLogResp = await _client.PostAsJsonAsync(
            $"/api/habits/{habit.Id}/logs",
            new RecordHabitLogRequest(
                LocalDate: new DateOnly(prevYear, 6, 15),
                Status: HabitLogStatus.Full,
                LoggedValue: 20m
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prevLogResp.StatusCode);

        var prevOverview = await _client.GetFromJsonAsync<HabitAnalyticsOverviewDto>(
            $"/api/analytics/overview?days=30&heatmapYear={prevYear}"
        );
        Assert.IsNotNull(prevOverview);
        Assert.AreEqual(prevYear, prevOverview.HeatmapYear);
        Assert.AreEqual(new DateOnly(prevYear, 1, 1), prevOverview.HeatmapStartDate);
        Assert.AreEqual(new DateOnly(prevYear, 12, 31), prevOverview.HeatmapEndDate);
        Assert.IsTrue(prevOverview.Heatmap.Count is 365 or 366);
        Assert.Contains(prevYear, prevOverview.AvailableHeatmapYears);
        Assert.AreEqual(
            1,
            prevOverview.Heatmap.Single(c => c.Date == new DateOnly(prevYear, 6, 15)).FullCount
        );

        // Dedicated 1-year heatmap endpoint supports rolling 12 months, calendar year selection, and goal/habit scope filtering
        var yearlyHeatmap = await _client.GetFromJsonAsync<ConsistencyHeatmapDto>(
            "/api/analytics/heatmap?days=365"
        );
        Assert.IsNotNull(yearlyHeatmap);
        Assert.HasCount(365, yearlyHeatmap.Cells);
        Assert.IsNull(yearlyHeatmap.Year);
        Assert.AreEqual(1, yearlyHeatmap.IncludedHabitsCount);
        Assert.Contains(prevYear, yearlyHeatmap.AvailableYears);

        var prevYearHeatmap = await _client.GetFromJsonAsync<ConsistencyHeatmapDto>(
            $"/api/analytics/heatmap?year={prevYear}"
        );
        Assert.IsNotNull(prevYearHeatmap);
        Assert.AreEqual(prevYear, prevYearHeatmap.Year);
        Assert.IsTrue(prevYearHeatmap.Cells.Count is 365 or 366);
        Assert.AreEqual(
            1,
            prevYearHeatmap.Cells.Single(c => c.Date == new DateOnly(prevYear, 6, 15)).FullCount
        );

        // Goal-level filtering covers linked habits and completed milestones
        var goalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(Title: "Build Aerobic Base")
        );
        Assert.AreEqual(HttpStatusCode.Created, goalResp.StatusCode);
        var goal = (await goalResp.Content.ReadFromJsonAsync<GoalDto>())!;

        var msResp = await _client.PostAsJsonAsync(
            $"/api/goals/{goal.Id}/milestones",
            new UpsertGoalMilestoneRequest(Title: "Base test", DueDate: today, IsCompleted: false)
        );
        Assert.AreEqual(HttpStatusCode.Created, msResp.StatusCode);
        var ms = (await msResp.Content.ReadFromJsonAsync<GoalMilestoneDto>())!;
        var toggleMsResp = await _client.PostAsJsonAsync(
            $"/api/goals/milestones/{ms.Id}/toggle?isCompleted=true",
            new { }
        );
        Assert.AreEqual(HttpStatusCode.OK, toggleMsResp.StatusCode);

        var goalHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Mobility Warmup", GoalId: goal.Id, StartDate: today)
        );
        Assert.AreEqual(HttpStatusCode.Created, goalHabitResp.StatusCode);

        var goalHeatmap = await _client.GetFromJsonAsync<ConsistencyHeatmapDto>(
            $"/api/analytics/heatmap?goalId={goal.Id}"
        );
        Assert.IsNotNull(goalHeatmap);
        Assert.AreEqual(1, goalHeatmap.IncludedHabitsCount);
        Assert.AreEqual(1, goalHeatmap.IncludedGoalsCount);
        var goalTodayCell = goalHeatmap.Cells.Single(c => c.Date == today);
        Assert.AreEqual(1, goalTodayCell.DueCount);
        Assert.AreEqual(1, goalTodayCell.MilestonesCompletedCount);
        Assert.AreEqual("partial", goalTodayCell.Level);

        var goalOverview = await _client.GetFromJsonAsync<HabitAnalyticsOverviewDto>(
            $"/api/analytics/overview?days=30&goalId={goal.Id}"
        );
        Assert.IsNotNull(goalOverview);
        Assert.AreEqual(1, goalOverview.ActiveHabitsCount);
        Assert.HasCount(1, goalOverview.GoalTimelines);

        // Other user sees zero leakage
        var otherOverview = await _otherUserClient.GetFromJsonAsync<HabitAnalyticsOverviewDto>(
            "/api/analytics/overview?days=30"
        );
        Assert.IsNotNull(otherOverview);
        Assert.AreEqual(0, otherOverview.ActiveHabitsCount);

        // 3. Progressive Ramp-Up emits user-confirmed proposal WITHOUT silently mutating habit TargetValue!
        var rampResp = await _client.PostAsJsonAsync("/api/analytics/ramp-up/evaluate", new { });
        Assert.AreEqual(HttpStatusCode.OK, rampResp.StatusCode);
        var rampResult = (await rampResp.Content.ReadFromJsonAsync<RampUpEvaluationResultDto>())!;
        Assert.AreEqual(1, rampResult.ProposalsCreated);
        Assert.AreEqual(CoachProposalType.RampTargetUp, rampResult.Proposals[0].Type);

        var habitBeforeAccept = await _client.GetFromJsonAsync<HabitDto>($"/api/habits/{habit.Id}");
        Assert.AreEqual(20m, habitBeforeAccept!.TargetValue); // Must NOT silently change!

        var acceptResp = await _client.PostAsJsonAsync(
            $"/api/coach/proposals/{rampResult.Proposals[0].Id}/respond",
            new RespondToProposalRequest(true)
        );
        Assert.AreEqual(HttpStatusCode.OK, acceptResp.StatusCode);

        var habitAfterAccept = await _client.GetFromJsonAsync<HabitDto>($"/api/habits/{habit.Id}");
        Assert.AreEqual(25m, habitAfterAccept!.TargetValue);

        // 4. JSON Export is valid archive and contains zero secret material; CSV neutralizes spreadsheet formulas
        var jsonText = await _client.GetStringAsync("/api/export/json");
        using (var doc = JsonDocument.Parse(jsonText))
        {
            Assert.IsTrue(doc.RootElement.TryGetProperty("habits", out _));
            Assert.IsTrue(doc.RootElement.TryGetProperty("habitLogs", out _));
        }
        StringAssert.Contains(jsonText, "Zone-2 Ergometer");
        Assert.DoesNotContain("EncryptedApiKey", jsonText, StringComparison.OrdinalIgnoreCase);

        var csvText = await _client.GetStringAsync("/api/export/csv");
        StringAssert.Contains(csvText, "HabitTitle,HabitKind");
        StringAssert.Contains(csvText, "'=HYPERLINK");

        // 5. Verify ALL 16 MCP tools are registered and get_habit_analytics executes cleanly
        var expectedTools = new[]
        {
            "get_today_plan",
            "get_habits",
            "create_or_update_habit",
            "log_habit",
            "log_slip",
            "manage_vacation_pass",
            "get_goals",
            "create_or_update_goal",
            "complete_milestone",
            "list_schedule_conflicts",
            "resolve_schedule_conflict",
            "propose_daily_schedule",
            "get_weekly_brief",
            "list_coach_proposals",
            "respond_to_coach_proposal",
            "get_habit_analytics",
        };
        var registeredNames = typeof(CoachMcpTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var tool in expectedTools)
        {
            Assert.Contains(tool, registeredNames, $"Missing expected PRD MCP tool: {tool}");
        }

        var patResp = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Analytics MCP", DateTimeOffset.UtcNow.AddDays(30))
        );
        var pat = (await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>())!;

        using var mcpHttpClient = _factory.CreateClient();
        mcpHttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            pat.PlaintextToken
        );
        await using var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(mcpHttpClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            },
            mcpHttpClient,
            ownsHttpClient: false
        );
        await using var mcpClient = await McpClient.CreateAsync(transport);

        var analyticsToolRes = await mcpClient.CallToolAsync(
            "get_habit_analytics",
            new Dictionary<string, object?> { ["days"] = 30 }
        );
        Assert.AreNotEqual(true, analyticsToolRes.IsError);
        StringAssert.Contains(
            ((TextContentBlock)analyticsToolRes.Content[0]).Text,
            "totalCompletions"
        );
    }

    [TestMethod]
    public async Task RunScheduledNudgeAndRampPassAsync_SuppressesAtRiskNudges_WhenHabitOrRoutineHasUpcomingBlockToday()
    {
        await RegisterAndAuthorizeAsync(_client, "nudgeblock@example.com", "nudgeblockuser");

        var prefsResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "America/Denver",
                ActiveDayStartLocal: "06:30",
                ActiveDayEndLocal: "22:30",
                QuietHoursStartLocal: "22:30",
                QuietHoursEndLocal: "06:30",
                EnableAtRiskNudgePush: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);

        var todayPlan = (await _client.GetFromJsonAsync<TodayPlanDto>("/api/today"))!;
        var today = todayPlan.LocalDate;
        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");

        var standaloneResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Late Night Mobility",
                CadenceType: HabitCadenceType.Daily,
                StartDate: today
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, standaloneResp.StatusCode);
        var standaloneHabit = (await standaloneResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var routineResp = await _client.PostAsJsonAsync(
            "/api/routines",
            new UpsertRoutineStackRequest(Name: "Wind Down Stack", ScheduleAsSingleBlock: true)
        );
        Assert.AreEqual(HttpStatusCode.Created, routineResp.StatusCode);
        var routine = (await routineResp.Content.ReadFromJsonAsync<RoutineStackDto>())!;

        var routineHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Evening Journal NMT",
                CadenceType: HabitCadenceType.Daily,
                StartDate: today.AddDays(-2),
                RoutineStackId: routine.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, routineHabitResp.StatusCode);
        var routineHabit = (await routineHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        // Yesterday miss activates Never-Miss-Twice on routineHabit
        var missResp = await _client.PostAsJsonAsync(
            $"/api/habits/{routineHabit.Id}/logs",
            new RecordHabitLogRequest(LocalDate: today.AddDays(-1), Status: HabitLogStatus.Missed)
        );
        Assert.AreEqual(HttpStatusCode.OK, missResp.StatusCode);

        // Schedule both for 9:45 PM – 10:15 PM local today
        var blockStartUtc = DeterministicScheduler.LocalToUtc(
            today,
            new TimeOnly(21, 45),
            denverTz
        );
        var blockEndUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(22, 15), denverTz);

        var standaloneBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Late Night Mobility",
                blockStartUtc,
                blockEndUtc,
                HabitId: standaloneHabit.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, standaloneBlockResp.StatusCode);

        var routineBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Wind Down Stack",
                blockStartUtc,
                blockEndUtc,
                RoutineStackId: routine.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, routineBlockResp.StatusCode);

        // At 7:05 PM local, both habits have upcoming blocks later tonight -> zero nudges sent
        var evening705Utc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(19, 5), denverTz);
        using (var scope = _factory.Services.CreateScope())
        {
            var analytics = scope.ServiceProvider.GetRequiredService<IAnalyticsService>();
            var sent = await analytics.RunScheduledNudgeAndRampPassAsync(evening705Utc);
            Assert.AreEqual(0, sent);
        }

        var feedBefore = (
            await _client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications")
        )!;
        var taskBefore = feedBefore
            .Items.Where(n => n.Type == NotificationType.TaskActivity)
            .ToList();
        Assert.IsEmpty(taskBefore);

        // Add an unscheduled habit AND a habit whose block already ended at 6:30 PM
        var unscheduledResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Afternoon Hydrate",
                CadenceType: HabitCadenceType.Daily,
                StartDate: today
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, unscheduledResp.StatusCode);

        var pastResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Earlier Walk",
                CadenceType: HabitCadenceType.Daily,
                StartDate: today
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, pastResp.StatusCode);
        var pastHabit = (await pastResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var pastBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Earlier Walk",
                DeterministicScheduler.LocalToUtc(today, new TimeOnly(18, 0), denverTz),
                DeterministicScheduler.LocalToUtc(today, new TimeOnly(18, 30), denverTz),
                HabitId: pastHabit.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, pastBlockResp.StatusCode);

        // At 7:05 PM local, At-Risk nudge fires for the unscheduled/ended habits ONLY
        using (var scope = _factory.Services.CreateScope())
        {
            var analytics = scope.ServiceProvider.GetRequiredService<IAnalyticsService>();
            var sent = await analytics.RunScheduledNudgeAndRampPassAsync(evening705Utc);
            Assert.AreEqual(1, sent);
        }

        var feedAfter = (
            await _client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications")
        )!;
        var taskAfter = feedAfter
            .Items.Where(n => n.Type == NotificationType.TaskActivity)
            .ToList();
        Assert.HasCount(1, taskAfter);
        Assert.AreEqual("At-Risk Habits Today", taskAfter[0].Title);
        StringAssert.Contains(taskAfter[0].Body, "2 due habit(s) left");
        Assert.IsFalse(taskAfter[0].Body.Contains("Late Night Mobility", StringComparison.Ordinal));
        Assert.IsFalse(taskAfter[0].Body.Contains("Evening Journal NMT", StringComparison.Ordinal));

        // Once the 9:45-10:15 PM block ends without a log, Never-Miss-Twice fires at 10:18 PM
        var afterBlockUtc = DeterministicScheduler.LocalToUtc(
            today,
            new TimeOnly(22, 18),
            denverTz
        );
        using (var scope = _factory.Services.CreateScope())
        {
            var analytics = scope.ServiceProvider.GetRequiredService<IAnalyticsService>();
            var sent = await analytics.RunScheduledNudgeAndRampPassAsync(afterBlockUtc);
            Assert.AreEqual(1, sent);
        }

        var feedLate = (await _client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications"))!;
        var taskLate = feedLate.Items.Where(n => n.Type == NotificationType.TaskActivity).ToList();
        Assert.HasCount(2, taskLate);
        Assert.IsTrue(
            taskLate.Any(n =>
                n.Title.Contains("Evening Journal NMT", StringComparison.Ordinal)
                && n.Title.Contains("Never Miss Twice", StringComparison.Ordinal)
            )
        );
    }

    [TestMethod]
    public async Task ExportJsonAndImportArchive_IsIdempotentAndRestoresEntities()
    {
        await RegisterAndAuthorizeAsync(_client, "export-src@example.com", "exportsrc");
        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Exported Mobility", EstimatedMinutes: 15)
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;
        await _client.PostAsJsonAsync(
            $"/api/habits/{habit.Id}/logs",
            new RecordHabitLogRequest(Status: HabitLogStatus.Full)
        );

        var archiveJson = await _client.GetStringAsync("/api/export/json");
        Assert.IsFalse(string.IsNullOrWhiteSpace(archiveJson));

        // Restore into a second fresh account
        using var targetClient = _factory.CreateClient();
        await RegisterAndAuthorizeAsync(targetClient, "export-dst@example.com", "exportdst");

        var firstImport = await targetClient.PostAsJsonAsync(
            "/api/export/import",
            new CoachArchiveImportRequest(archiveJson)
        );
        Assert.AreEqual(HttpStatusCode.OK, firstImport.StatusCode);
        var firstResult = (await firstImport.Content.ReadFromJsonAsync<CoachImportResultDto>())!;
        Assert.AreEqual(1, firstResult.HabitsImported);
        Assert.AreEqual(1, firstResult.HabitLogsImported);

        // Second import of identical JSON is idempotent and skips duplicates
        var secondImport = await targetClient.PostAsJsonAsync(
            "/api/export/import",
            new CoachArchiveImportRequest(archiveJson)
        );
        Assert.AreEqual(HttpStatusCode.OK, secondImport.StatusCode);
        var secondResult = (await secondImport.Content.ReadFromJsonAsync<CoachImportResultDto>())!;
        Assert.AreEqual(0, secondResult.HabitsImported);
        Assert.IsGreaterThanOrEqualTo(1, secondResult.SkippedDuplicates);
    }

    [TestMethod]
    public async Task Preferences_RoundTripsAutoWeeklyBriefAndOnboardingFlags()
    {
        await RegisterAndAuthorizeAsync(_client, "pref-flags@example.com", "prefflags");

        var putResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                AutoWeeklyBriefEnabled: false,
                HasCompletedOnboarding: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, putResp.StatusCode);

        var prefs = (await _client.GetFromJsonAsync<UserCoachPreferencesDto>("/api/preferences"))!;
        Assert.IsFalse(prefs.AutoWeeklyBriefEnabled);
        Assert.IsTrue(prefs.HasCompletedOnboarding);
    }

    private static async Task<AuthResponse> RegisterAndAuthorizeAsync(
        HttpClient client,
        string email,
        string username
    )
    {
        var resp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, resp.StatusCode);
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }
}
