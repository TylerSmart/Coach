using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Ai;
using App.Core.Analytics;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Notifications;
using App.Core.Scheduling;
using App.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class CoachAiIntegrationTests
{
    private AiTestWebApplicationFactory _factory = null!;
    private HttpClient _adminClient = null!;
    private HttpClient _memberClient = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AiTestWebApplicationFactory();
        _adminClient = _factory.CreateClient();
        _memberClient = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _adminClient.Dispose();
        _memberClient.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task AdminLlmSettings_EnforcesAdminPolicy_EncryptsApiKey_AndMapsWorkflows()
    {
        var adminAuth = await RegisterAndAuthorizeAsync(
            _adminClient,
            "llmadmin@example.com",
            "llmadmin"
        );
        Assert.IsTrue(adminAuth.IsAdmin);

        var memberAuth = await RegisterAndAuthorizeAsync(
            _memberClient,
            "llmmember@example.com",
            "llmmember"
        );
        Assert.IsFalse(memberAuth.IsAdmin);

        // Non-admin must get 403 Forbidden
        var forbiddenResp = await _memberClient.GetAsync("/api/admin/llm");
        Assert.AreEqual(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        // Admin creates Ollama LAN connection with secret API key
        var connResp = await _adminClient.PostAsJsonAsync(
            "/api/admin/llm/connections",
            new UpsertLlmConnectionRequest(
                Name: "Home Studio GPU",
                Provider: LlmProvider.OpenAiCompatible,
                BaseUrl: "http://192.168.1.50:1234",
                ApiKey: "super-secret-lan-key",
                MaxConcurrentRequests: 1
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, connResp.StatusCode);
        var conn = (await connResp.Content.ReadFromJsonAsync<LlmConnectionDto>())!;
        Assert.IsTrue(conn.HasApiKey);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.LlmConnections.FirstAsync(c => c.Id == conn.Id);
            Assert.IsNotNull(entity.EncryptedApiKey);
            Assert.AreNotEqual("super-secret-lan-key", entity.EncryptedApiKey);
        }

        // Probe models
        var probeResp = await _adminClient.PostAsJsonAsync(
            $"/api/admin/llm/connections/{conn.Id}/probe",
            new { }
        );
        Assert.AreEqual(HttpStatusCode.OK, probeResp.StatusCode);
        var probe = (await probeResp.Content.ReadFromJsonAsync<LlmConnectionTestResultDto>())!;
        Assert.IsTrue(probe.IsReachable);
        Assert.Contains("qwen2.5:14b", probe.Models);

        // Add model, profile, and assign both workflows
        var modelResp = await _adminClient.PostAsJsonAsync(
            "/api/admin/llm/models",
            new UpsertLlmModelConfigurationRequest(conn.Id, "qwen2.5:14b", "Qwen 14B")
        );
        Assert.AreEqual(HttpStatusCode.Created, modelResp.StatusCode);
        var model = (await modelResp.Content.ReadFromJsonAsync<LlmModelConfigurationDto>())!;

        var profileResp = await _adminClient.PostAsJsonAsync(
            "/api/admin/llm/profiles",
            new UpsertLlmModelProfileRequest(model.Id, "Balanced Reasoning", EnableThinking: true)
        );
        Assert.AreEqual(HttpStatusCode.Created, profileResp.StatusCode);
        var profile = (await profileResp.Content.ReadFromJsonAsync<LlmModelProfileDto>())!;

        var wfResp = await _adminClient.PutAsJsonAsync(
            "/api/admin/llm/workflows",
            new UpdateLlmWorkflowAssignmentsRequest(profile.Id, profile.Id)
        );
        Assert.AreEqual(HttpStatusCode.OK, wfResp.StatusCode);

        var status = await _memberClient.GetFromJsonAsync<CoachAiStatusDto>("/api/coach/status");
        Assert.IsNotNull(status);
        Assert.IsTrue(status.FastWorkflowConfigured);
        Assert.IsTrue(status.ReasoningWorkflowConfigured);
    }

    [TestMethod]
    public async Task LocalRoastParity_AutoCreatesUndeletableDefaultsProfile_MasksApiKey_AndSupportsConnectionTest()
    {
        await RegisterAndAuthorizeAsync(_adminClient, "parityadmin@example.com", "parityadmin");

        var connResp = await _adminClient.PostAsJsonAsync(
            "/api/admin/llm/connections",
            new UpsertLlmConnectionRequest(
                Name: "Local Studio",
                Provider: LlmProvider.OpenAiCompatible,
                BaseUrl: "http://192.168.1.50:1234",
                ApiKey: "secret-key-9876",
                MaxConcurrentRequests: 2,
                EnableRateLimitSafeguards: false,
                DailyQuotaResetTimezone: "America/Los_Angeles",
                DailyQuotaResetTime: "01:00"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, connResp.StatusCode);
        var conn = (await connResp.Content.ReadFromJsonAsync<LlmConnectionDto>())!;
        Assert.IsNotNull(conn.ApiKeyMasked);
        StringAssert.Contains(conn.ApiKeyMasked, "9876");
        Assert.DoesNotContain("secret-key-", conn.ApiKeyMasked);
        Assert.IsFalse(conn.EnableRateLimitSafeguards);
        Assert.AreEqual("America/Los_Angeles", conn.DailyQuotaResetTimezone);
        Assert.AreEqual("01:00", conn.DailyQuotaResetTime);

        // Test connection endpoint using saved ConnectionId
        var testResp = await _adminClient.PostAsJsonAsync(
            "/api/admin/llm/connections/test",
            new TestLlmConnectionRequest(
                ConnectionId: conn.Id,
                Provider: LlmProvider.OpenAiCompatible,
                BaseUrl: "http://192.168.1.50:1234"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, testResp.StatusCode);
        var testResult = (await testResp.Content.ReadFromJsonAsync<LlmConnectionTestResultDto>())!;
        Assert.IsTrue(testResult.IsReachable);
        CollectionAssert.Contains(testResult.Models.ToList(), "qwen2.5:14b");

        // Creating a model auto-creates the undeletable "Defaults" profile + preserves GPU layers & quota schedule
        var modelResp = await _adminClient.PostAsJsonAsync(
            "/api/admin/llm/models",
            new UpsertLlmModelConfigurationRequest(
                conn.Id,
                "qwen2.5:14b",
                "Qwen 14B",
                OllamaGpuLayers: 24,
                DailyQuotaResetTimezone: "America/Denver",
                DailyQuotaResetTime: "02:30"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, modelResp.StatusCode);
        var model = (await modelResp.Content.ReadFromJsonAsync<LlmModelConfigurationDto>())!;
        Assert.AreNotEqual(Guid.Empty, model.DefaultProfileId);
        Assert.AreEqual(1, model.ProfileCount);
        Assert.AreEqual(24, model.OllamaGpuLayers);
        Assert.AreEqual("America/Denver", model.DailyQuotaResetTimezone);
        Assert.AreEqual("02:30", model.DailyQuotaResetTime);

        var overview = await _adminClient.GetFromJsonAsync<LlmSettingsOverviewDto>(
            "/api/admin/llm"
        );
        Assert.IsNotNull(overview);
        var defaultsProfile = overview.Profiles.FirstOrDefault(p => p.Id == model.DefaultProfileId);
        Assert.IsNotNull(defaultsProfile);
        Assert.IsTrue(defaultsProfile.IsDefault);
        Assert.AreEqual(LlmProfileDefaults.DefaultDisplayName, defaultsProfile.Name);

        // Cannot delete Defaults profile -> 409 Conflict
        var delDefaultResp = await _adminClient.DeleteAsync(
            $"/api/admin/llm/profiles/{defaultsProfile.Id}"
        );
        Assert.AreEqual(HttpStatusCode.Conflict, delDefaultResp.StatusCode);

        // Cannot rename Defaults profile -> 400 BadRequest
        var renameDefaultResp = await _adminClient.PutAsJsonAsync(
            $"/api/admin/llm/profiles/{defaultsProfile.Id}",
            new UpsertLlmModelProfileRequest(model.Id, "Renamed Profile")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, renameDefaultResp.StatusCode);

        // Tuning updates on Defaults profile (keeping "Defaults" name) succeed -> 200 OK
        var tuneDefaultResp = await _adminClient.PutAsJsonAsync(
            $"/api/admin/llm/profiles/{defaultsProfile.Id}",
            new UpsertLlmModelProfileRequest(
                model.Id,
                LlmProfileDefaults.DefaultDisplayName,
                Temperature: 0.45,
                Summary: "Tuned defaults"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, tuneDefaultResp.StatusCode);
        var tuned = (await tuneDefaultResp.Content.ReadFromJsonAsync<LlmModelProfileDto>())!;
        Assert.AreEqual(0.45, tuned.Temperature);
        Assert.AreEqual("Tuned defaults", tuned.Summary);
    }

    [TestMethod]
    public async Task OfflineLlmHostResilience_ArchitectReview_BriefProposals_AndChatProposalsWorkSafely()
    {
        await RegisterAndAuthorizeAsync(_adminClient, "aiowner@example.com", "aiowner");
        await ConfigureWorkflowsAsync();

        // Create a real habit so LLM proposals can reference a valid user habit ID
        var habitResp = await _adminClient.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Evening Mobility",
                MinimumViableTitle: null,
                WhyStatement: "Stay pain-free"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        // 1. Offline LLM host -> Goal Architect job transitions cleanly to WaitingForLlmHost
        _factory.FakeLlmClient.SimulateOffline = true;
        var offlineJobResp = await _adminClient.PostAsJsonAsync(
            "/api/coach/architect",
            new GoalArchitectRequest("Run a 10K safely by October")
        );
        Assert.AreEqual(HttpStatusCode.OK, offlineJobResp.StatusCode);
        var offlineJob = (await offlineJobResp.Content.ReadFromJsonAsync<CoachAiJobDto>())!;
        Assert.AreEqual(CoachAiJobStatus.WaitingForLlmHost, offlineJob.Status);
        Assert.IsNotNull(offlineJob.NextRetryAt);

        // Host comes back online -> background retry processes WaitingForLlmHost job cleanly without losing it!
        _factory.FakeLlmClient.SimulateOffline = false;
        _factory.FakeLlmClient.NextChatResponseJson = JsonSerializer.Serialize(
            new
            {
                goalTitle = "10K Fall Readiness",
                description = "Gradual aerobic progression",
                whyStatement = "Feel energized",
                targetOffsetDays = 75,
                milestones = new[]
                {
                    new { title = "Consistent 3x/wk for 3 weeks", targetOffsetDays = 21 },
                },
                habits = new[]
                {
                    new
                    {
                        title = "Easy Zone-2 Jog",
                        kind = "Build",
                        cadenceType = "TimesPerWeek",
                        timesPerWeekTarget = 3,
                        minimumViableTitle = "10-min brisk walk",
                        cueText = "Right after work",
                        ifThenPlan = "If raining, walk indoors.",
                        whyStatement = "Build tendon resilience",
                        estimatedMinutes = 30,
                    },
                },
            }
        );

        using (var scope = _factory.Services.CreateScope())
        {
            var aiService = scope.ServiceProvider.GetRequiredService<ICoachAiService>();
            var processed = await aiService.ProcessJobAsync(offlineJob.Id);
            Assert.IsTrue(processed);
        }

        var completedJob = await _adminClient.GetFromJsonAsync<CoachAiJobDto>(
            $"/api/coach/jobs/{offlineJob.Id}"
        );
        Assert.IsNotNull(completedJob);
        Assert.AreEqual(CoachAiJobStatus.Succeeded, completedJob.Status);
        StringAssert.Contains(completedJob.ResultJson!, "10K Fall Readiness");

        // Verify Goal Architect NEVER silently saved goals/habits into the database yet!
        var goalsBeforeSave = await _adminClient.GetFromJsonAsync<List<GoalDto>>("/api/goals");
        Assert.IsEmpty(goalsBeforeSave!);

        // 2. Weekly Brief creates structured CoachProposal; Accept mutates habit, Dismiss does not!
        _factory.FakeLlmClient.NextChatResponseJson = JsonSerializer.Serialize(
            new
            {
                summaryMarkdown = "Strong consistency on Evening Mobility.",
                highlights = new[] { "Kept baseline alive" },
                frictionInsights = new[] { "Evenings after 8pm carry higher fatigue." },
                proposals = new object[]
                {
                    new
                    {
                        type = "SetMinimumViable",
                        title = "Set 3-minute stretch floor",
                        rationale = "Prevents skipped evenings when tired.",
                        habitId = habit.Id,
                        minimumViableTitle = "3-minute calf & hip stretch",
                    },
                    new
                    {
                        type = "UpdateHabitTarget",
                        title = "Raise target to 25 min",
                        rationale = "Optional increase.",
                        habitId = habit.Id,
                        newEstimatedMinutes = 25,
                    },
                },
            }
        );

        var briefJobResp = await _adminClient.PostAsJsonAsync(
            "/api/coach/briefs/generate",
            new { }
        );
        Assert.AreEqual(HttpStatusCode.OK, briefJobResp.StatusCode);

        var briefs = await _adminClient.GetFromJsonAsync<List<WeeklyCoachingBriefDto>>(
            "/api/coach/briefs"
        );
        Assert.HasCount(1, briefs!);
        Assert.HasCount(2, briefs![0].Proposals);

        var acceptProp = briefs[0].Proposals[0];
        var dismissProp = briefs[0].Proposals[1];

        var acceptResp = await _adminClient.PostAsJsonAsync(
            $"/api/coach/proposals/{acceptProp.Id}/respond",
            new RespondToProposalRequest(true)
        );
        Assert.AreEqual(HttpStatusCode.OK, acceptResp.StatusCode);

        var dismissResp = await _adminClient.PostAsJsonAsync(
            $"/api/coach/proposals/{dismissProp.Id}/respond",
            new RespondToProposalRequest(false)
        );
        Assert.AreEqual(HttpStatusCode.OK, dismissResp.StatusCode);

        var updatedHabit = await _adminClient.GetFromJsonAsync<HabitDto>($"/api/habits/{habit.Id}");
        Assert.AreEqual("3-minute calf & hip stretch", updatedHabit!.MinimumViableTitle);
        Assert.AreEqual(20, updatedHabit.EstimatedMinutes); // Dismissed proposal did not apply!

        // 3. Coach Chat returns inline proposals without mutating user data
        var convResp = await _adminClient.PostAsJsonAsync(
            "/api/coach/conversations",
            new CreateConversationRequest("Evening friction")
        );
        Assert.AreEqual(HttpStatusCode.Created, convResp.StatusCode);
        var conv = (await convResp.Content.ReadFromJsonAsync<CoachConversationDto>())!;

        _factory.FakeLlmClient.NextChatResponseJson = JsonSerializer.Serialize(
            new
            {
                reply = "Let's shift Evening Mobility to an earlier 17:30 window.",
                proposals = new[]
                {
                    new
                    {
                        type = "AdjustHabitWindow",
                        title = "Shift Evening Mobility to 17:30–18:30",
                        rationale = "Avoid late-evening fatigue.",
                        habitId = habit.Id,
                        preferredWindowStartLocal = "17:30",
                        preferredWindowEndLocal = "18:30",
                    },
                },
            }
        );

        var msgResp = await _adminClient.PostAsJsonAsync(
            $"/api/coach/conversations/{conv.Id}/messages",
            new SendCoachMessageRequest("I keep crashing at 9pm.")
        );
        Assert.AreEqual(HttpStatusCode.OK, msgResp.StatusCode);
        var chatRes = (await msgResp.Content.ReadFromJsonAsync<SendCoachMessageResponseDto>())!;
        Assert.HasCount(1, chatRes.AssistantMessage.Proposals);

        // Habit window MUST remain untouched until user clicks Accept!
        var habitUnchanged = await _adminClient.GetFromJsonAsync<HabitDto>(
            $"/api/habits/{habit.Id}"
        );
        Assert.IsNull(habitUnchanged!.PreferredWindowStartLocal);

        // 4. Offline deterministic fallback for SOS; removed ritual/check-in endpoints return 404
        _factory.FakeLlmClient.SimulateOffline = true;
        var sos = await (
            await _adminClient.PostAsJsonAsync(
                "/api/coach/sos-pep-talk",
                new SosPepTalkRequest(habit.Id)
            )
        ).Content.ReadFromJsonAsync<SosPepTalkResponseDto>();
        Assert.IsTrue(sos!.UsedFallback);

        var removedRitualResp = await _adminClient.PostAsJsonAsync(
            "/api/coach/ritual-briefing",
            new { period = "Morning" }
        );
        Assert.AreEqual(HttpStatusCode.NotFound, removedRitualResp.StatusCode);

        var removedCheckInResp = await _adminClient.PutAsJsonAsync(
            "/api/today/check-in",
            new { morningIntention = "Removed" }
        );
        Assert.AreEqual(HttpStatusCode.NotFound, removedCheckInResp.StatusCode);

        // 5. MCP tools: get_weekly_brief, list_coach_proposals, respond_to_coach_proposal
        var patResp = await _adminClient.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Coach AI MCP", DateTimeOffset.UtcNow.AddDays(30))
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

        var pendingToolsRes = await mcpClient.CallToolAsync(
            "list_coach_proposals",
            new Dictionary<string, object?> { ["status"] = "Pending" }
        );
        Assert.AreNotEqual(true, pendingToolsRes.IsError);
        var chatProposalId = chatRes.AssistantMessage.Proposals[0].Id;
        StringAssert.Contains(
            ((TextContentBlock)pendingToolsRes.Content[0]).Text,
            chatProposalId.ToString()
        );

        var respondMcpRes = await mcpClient.CallToolAsync(
            "respond_to_coach_proposal",
            new Dictionary<string, object?> { ["proposalId"] = chatProposalId, ["accept"] = true }
        );
        Assert.AreNotEqual(true, respondMcpRes.IsError);

        var habitAfterMcp = await _adminClient.GetFromJsonAsync<HabitDto>(
            $"/api/habits/{habit.Id}"
        );
        Assert.AreEqual("17:30", habitAfterMcp!.PreferredWindowStartLocal);
    }

    [TestMethod]
    public async Task DeterministicFallbacks_ArchitectTimeframe_ZeroMomentumBrief_AndChatIntentsWork()
    {
        await RegisterAndAuthorizeAsync(_adminClient, "aidet@example.com", "aidetuser");

        // Create a habit with 0% momentum and no minimum viable floor
        var habitResp = await _adminClient.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Morning Stretch", EstimatedMinutes: 20)
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);

        // 1. Deterministic Goal Architect without configured LLM workflow -> immediate Succeeded with timeframe + recurrence
        var archResp = await _adminClient.PostAsJsonAsync(
            "/api/coach/architect",
            new GoalArchitectRequest("I want to write a book draft in 3 months")
        );
        Assert.AreEqual(HttpStatusCode.OK, archResp.StatusCode);
        var archJob = (await archResp.Content.ReadFromJsonAsync<CoachAiJobDto>())!;
        Assert.AreEqual(CoachAiJobStatus.Succeeded, archJob.Status);
        Assert.IsFalse(string.IsNullOrWhiteSpace(archJob.ResultJson));
        var draft = JsonSerializer.Deserialize<GoalArchitectDraftDto>(
            archJob.ResultJson!,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );
        Assert.IsNotNull(draft);
        Assert.HasCount(2, draft.Habits);
        Assert.AreEqual(CoachWeekdayMask.Sunday, draft.Habits[1].WeekdaysMask);

        // 2. Deterministic Weekly Brief on 0%-momentum habits -> does not claim Strongest momentum
        var briefResp = await _adminClient.PostAsJsonAsync("/api/coach/briefs/generate", new { });
        Assert.AreEqual(HttpStatusCode.OK, briefResp.StatusCode);
        var briefs = await _adminClient.GetFromJsonAsync<List<WeeklyCoachingBriefDto>>(
            "/api/coach/briefs"
        );
        Assert.IsNotNull(briefs);
        Assert.HasCount(1, briefs);
        Assert.IsFalse(
            briefs[0]
                .Highlights.Any(h =>
                    h.Contains("Strongest momentum", StringComparison.OrdinalIgnoreCase)
                ),
            "Zero-momentum brief should not label a 0% habit as Strongest momentum."
        );

        // Log a slip with TooTired tag so slip/trigger chat reflects live friction data
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;
        await _adminClient.PostAsJsonAsync(
            $"/api/habits/{habit.Id}/logs",
            new RecordHabitLogRequest(Status: HabitLogStatus.Slipped, SlipReasonTags: ["TooTired"])
        );

        // 3. Deterministic Chat intent matching (triggers/slips & schedule overload)
        var convResp = await _adminClient.PostAsJsonAsync(
            "/api/coach/conversations",
            new CreateConversationRequest("Intent check")
        );
        Assert.AreEqual(HttpStatusCode.Created, convResp.StatusCode);
        var conv = (await convResp.Content.ReadFromJsonAsync<CoachConversationDto>())!;

        var slipChat = await (
            await _adminClient.PostAsJsonAsync(
                $"/api/coach/conversations/{conv.Id}/messages",
                new SendCoachMessageRequest("What triggers caused me to slip this week?")
            )
        ).Content.ReadFromJsonAsync<SendCoachMessageResponseDto>();
        Assert.IsNotNull(slipChat);
        StringAssert.Contains(slipChat.AssistantMessage.Content, "TooTired");
        Assert.IsNotEmpty(slipChat.AssistantMessage.Proposals);

        var overloadChat = await (
            await _adminClient.PostAsJsonAsync(
                $"/api/coach/conversations/{conv.Id}/messages",
                new SendCoachMessageRequest("My calendar is overloaded with meetings tomorrow")
            )
        ).Content.ReadFromJsonAsync<SendCoachMessageResponseDto>();
        Assert.IsNotNull(overloadChat);
        StringAssert.Contains(overloadChat.AssistantMessage.Content, "Coach block(s)");
    }

    [TestMethod]
    public async Task MorningMotivation_SkipsWhenUnconfiguredOrOffline_AndSendsOnceWhenConfigured()
    {
        await RegisterAndAuthorizeAsync(_adminClient, "morningadmin@example.com", "morningadmin");

        await _adminClient.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "America/Denver",
                ActiveDayStartLocal: "06:30",
                ActiveDayEndLocal: "22:00",
                QuietHoursStartLocal: "22:30",
                QuietHoursEndLocal: "06:30",
                AiEnabled: true,
                EnableMorningMotivationPush: true,
                MorningMotivationTimeLocal: "07:00"
            )
        );

        await _adminClient.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Morning Mobility", CadenceType: HabitCadenceType.Daily)
        );

        var today = (await _adminClient.GetFromJsonAsync<TodayPlanDto>("/api/today"))!.LocalDate;
        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var morning715Utc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(7, 15), denverTz);

        // 1. No LLM workflow configured -> skips cleanly (0 notifications, test endpoint reports SkippedReason)
        var unconfiguredTest = await (
            await _adminClient.PostAsJsonAsync("/api/coach/morning-motivation/test", new { })
        ).Content.ReadFromJsonAsync<MorningMotivationResultDto>();
        Assert.IsNotNull(unconfiguredTest);
        Assert.IsFalse(unconfiguredTest.Sent);
        StringAssert.Contains(unconfiguredTest.SkippedReason ?? "", "No local LLM");

        using (var scope = _factory.Services.CreateScope())
        {
            var analytics = scope.ServiceProvider.GetRequiredService<IAnalyticsService>();
            var sent = await analytics.RunScheduledNudgeAndRampPassAsync(morning715Utc);
            Assert.AreEqual(0, sent);
        }

        // 2. Configure workflows, simulate offline LLM host -> skips cleanly without fallback
        await ConfigureWorkflowsAsync();
        _factory.FakeLlmClient.SimulateOffline = true;

        var offlineTest = await (
            await _adminClient.PostAsJsonAsync("/api/coach/morning-motivation/test", new { })
        ).Content.ReadFromJsonAsync<MorningMotivationResultDto>();
        Assert.IsNotNull(offlineTest);
        Assert.IsFalse(offlineTest.Sent);
        StringAssert.Contains(offlineTest.SkippedReason ?? "", "unavailable");

        // 3. Bring LLM host online -> scheduled pass sends 1 morning motivation notification & deduplicates same day
        _factory.FakeLlmClient.SimulateOffline = false;
        _factory.FakeLlmClient.NextChatResponseJson = JsonSerializer.Serialize(
            new
            {
                title = "Fresh start for Morning Mobility",
                body = "Start your morning cleanly with one deliberate Morning Mobility session.",
            }
        );

        using (var scope = _factory.Services.CreateScope())
        {
            var analytics = scope.ServiceProvider.GetRequiredService<IAnalyticsService>();
            var sent1 = await analytics.RunScheduledNudgeAndRampPassAsync(morning715Utc);
            Assert.AreEqual(1, sent1);

            // Second run same morning -> skipped via LastMorningMotivationLocalDate
            var sent2 = await analytics.RunScheduledNudgeAndRampPassAsync(
                morning715Utc.AddMinutes(10)
            );
            Assert.AreEqual(0, sent2);
        }

        var feed = (
            await _adminClient.GetFromJsonAsync<NotificationFeedDto>("/api/notifications")
        )!;
        Assert.HasCount(
            1,
            feed.Items.Where(n => n.Title == "Fresh start for Morning Mobility").ToList()
        );

        // 4. Test endpoint succeeds when LLM is online
        var liveTest = await (
            await _adminClient.PostAsJsonAsync("/api/coach/morning-motivation/test", new { })
        ).Content.ReadFromJsonAsync<MorningMotivationResultDto>();
        Assert.IsNotNull(liveTest);
        Assert.IsTrue(liveTest.Sent);
        Assert.AreEqual("Fresh start for Morning Mobility", liveTest.Title);
    }

    private async Task ConfigureWorkflowsAsync()
    {
        var conn = (
            await (
                await _adminClient.PostAsJsonAsync(
                    "/api/admin/llm/connections",
                    new UpsertLlmConnectionRequest(
                        Name: "Local Ollama",
                        Provider: LlmProvider.Ollama,
                        BaseUrl: "http://127.0.0.1:11434",
                        MaxConcurrentRequests: 1
                    )
                )
            ).Content.ReadFromJsonAsync<LlmConnectionDto>()
        )!;
        var model = (
            await (
                await _adminClient.PostAsJsonAsync(
                    "/api/admin/llm/models",
                    new UpsertLlmModelConfigurationRequest(conn.Id, "qwen2.5:14b")
                )
            ).Content.ReadFromJsonAsync<LlmModelConfigurationDto>()
        )!;
        var profile = (
            await (
                await _adminClient.PostAsJsonAsync(
                    "/api/admin/llm/profiles",
                    new UpsertLlmModelProfileRequest(model.Id, "Default Profile")
                )
            ).Content.ReadFromJsonAsync<LlmModelProfileDto>()
        )!;
        await _adminClient.PutAsJsonAsync(
            "/api/admin/llm/workflows",
            new UpdateLlmWorkflowAssignmentsRequest(profile.Id, profile.Id)
        );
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

    private sealed class AiTestWebApplicationFactory : AppWebApplicationFactory
    {
        public FakeCoachLlmClient FakeLlmClient { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICoachLlmClient>();
                services.AddSingleton<ICoachLlmClient>(FakeLlmClient);
            });
        }
    }

    private sealed class FakeCoachLlmClient : ICoachLlmClient
    {
        public bool SimulateOffline { get; set; }
        public string NextChatResponseJson { get; set; } = "{}";

        public Task<LlmConnectionTestResultDto> ProbeAndListModelsAsync(
            LlmProvider provider,
            string baseUrl,
            string? apiKey,
            int timeoutSeconds = 15,
            CancellationToken cancellationToken = default
        )
        {
            if (SimulateOffline)
            {
                return Task.FromResult(
                    new LlmConnectionTestResultDto(
                        false,
                        provider,
                        baseUrl,
                        5,
                        [],
                        "Connection refused"
                    )
                );
            }

            return Task.FromResult(
                new LlmConnectionTestResultDto(
                    IsReachable: true,
                    Provider: provider,
                    NormalizedBaseUrl: baseUrl,
                    LatencyMs: 14,
                    Models: ["qwen2.5:14b", "llama3.2:3b"],
                    ErrorMessage: null
                )
            );
        }

        public Task<LlmChatResult> SendChatAsync(
            EffectiveLlmProfileConfig config,
            IReadOnlyList<LlmChatMessage> messages,
            bool expectJson = false,
            CancellationToken cancellationToken = default
        )
        {
            if (SimulateOffline)
            {
                throw new LlmHostUnavailableException("Simulated LAN GPU host offline.");
            }

            return Task.FromResult(new LlmChatResult(NextChatResponseJson, config.ModelName, 25));
        }
    }
}
