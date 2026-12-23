using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Coach;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class CoachCoreIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<AuthResponse> RegisterAndAuthenticateAsync(
        HttpClient client,
        string email,
        string username
    )
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    [TestMethod]
    public async Task GoalsHabitsRoutinesTodayAndOfflineSync_FullUserFlow_WorksEndToEnd()
    {
        await RegisterAndAuthenticateAsync(_client, "coach1@example.com", "coachuser1");

        // 1. Seeded Life Areas exist
        var areas = await _client.GetFromJsonAsync<List<LifeAreaDto>>("/api/life-areas");
        Assert.IsNotNull(areas);
        Assert.IsGreaterThanOrEqualTo(6, areas.Count);
        var healthArea = areas.First(a => a.Name.Contains("Health"));

        // 2. Preferences update
        var prefsResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "UTC",
                ActiveDayStartLocal: "06:30",
                ActiveDayEndLocal: "22:00",
                QuietHoursStartLocal: "22:30",
                QuietHoursEndLocal: "06:00",
                EnergyPeakWindow: EnergyPeakWindow.Morning,
                AiEnabled: true,
                PersonaPreset: CoachPersonaPreset.DirectToughLove,
                PersonalContextNote: "Keep me consistent during busy weeks"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);
        var updatedPrefs = await prefsResp.Content.ReadFromJsonAsync<UserCoachPreferencesDto>();
        Assert.IsNotNull(updatedPrefs);
        Assert.AreEqual(CoachPersonaPreset.DirectToughLove, updatedPrefs.PersonaPreset);

        // 3. Create Goal + Milestones
        var goalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(
                Title: "Run a 10K",
                LifeAreaId: healthArea.Id,
                WhyStatement: "Build stamina and clear my head",
                TargetDate: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(90)
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, goalResp.StatusCode);
        var goal = await goalResp.Content.ReadFromJsonAsync<GoalDto>();
        Assert.IsNotNull(goal);

        var milestoneResp = await _client.PostAsJsonAsync(
            $"/api/goals/{goal.Id}/milestones",
            new UpsertGoalMilestoneRequest(
                Title: "Complete 5K time trial",
                DueDate: DateOnly.FromDateTime(DateTime.UtcNow)
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, milestoneResp.StatusCode);
        var milestone = await milestoneResp.Content.ReadFromJsonAsync<GoalMilestoneDto>();
        Assert.IsNotNull(milestone);

        // 4. Create Routine Stack + Build & Quantitative & Quit/Avoid Habits
        var todayDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var buildHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Morning Run",
                Kind: HabitKind.Build,
                GoalId: goal.Id,
                LifeAreaId: healthArea.Id,
                StartDate: todayDate.AddDays(-2),
                MinimumViableTitle: "10-minute brisk walk",
                CueText: "Right after putting on coffee",
                IfThenPlan: "If it rains, do indoor mobility for 10 min",
                WhyStatement: "Feel energized before work",
                EstimatedMinutes: 30
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, buildHabitResp.StatusCode);
        var buildHabit = await buildHabitResp.Content.ReadFromJsonAsync<HabitDto>();
        Assert.IsNotNull(buildHabit);

        var capHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Limit Caffeine",
                Kind: HabitKind.QuitAvoid,
                LifeAreaId: healthArea.Id,
                StartDate: todayDate.AddDays(-2),
                MaxAllowedValue: 2m,
                TargetUnit: "coffees"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, capHabitResp.StatusCode);
        var capHabit = await capHabitResp.Content.ReadFromJsonAsync<HabitDto>();
        Assert.IsNotNull(capHabit);

        var routineResp = await _client.PostAsJsonAsync(
            "/api/routines",
            new UpsertRoutineStackRequest(
                Name: "Morning Startup",
                PreferredWindowStartLocal: "07:00",
                PreferredWindowEndLocal: "08:00",
                OrderedHabitIds: [buildHabit.Id]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, routineResp.StatusCode);

        // 5. Log Yesterday Missing/Slip on BuildHabit to verify NeverMissTwice, then Quit/Avoid Cap
        var slipResp = await _client.PostAsJsonAsync(
            $"/api/habits/{buildHabit.Id}/logs",
            new RecordHabitLogRequest(
                LocalDate: todayDate.AddDays(-1),
                Status: HabitLogStatus.Slipped,
                SlipReasonTags: [CoachSlipReasonTags.TooTired],
                Note: "Slept late"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, slipResp.StatusCode);

        var withinCapResp = await _client.PostAsJsonAsync(
            $"/api/habits/{capHabit.Id}/logs",
            new RecordHabitLogRequest(LocalDate: todayDate, LoggedValue: 2m)
        );
        Assert.AreEqual(HttpStatusCode.OK, withinCapResp.StatusCode);
        var withinCapLog = await withinCapResp.Content.ReadFromJsonAsync<HabitLogDto>();
        Assert.IsNotNull(withinCapLog);
        Assert.AreEqual(HabitLogStatus.Full, withinCapLog.Status);

        // Exceed cap on previous day -> Slipped
        var overCapResp = await _client.PostAsJsonAsync(
            $"/api/habits/{capHabit.Id}/logs",
            new RecordHabitLogRequest(LocalDate: todayDate.AddDays(-1), LoggedValue: 3m)
        );
        Assert.AreEqual(HttpStatusCode.OK, overCapResp.StatusCode);
        var overCapLog = await overCapResp.Content.ReadFromJsonAsync<HabitLogDto>();
        Assert.IsNotNull(overCapLog);
        Assert.AreEqual(HabitLogStatus.Slipped, overCapLog.Status);

        // 6. Inspect Today Plan & SOS context
        var todayPlan = await _client.GetFromJsonAsync<TodayPlanDto>(
            $"/api/today?date={todayDate:yyyy-MM-dd}"
        );
        Assert.IsNotNull(todayPlan);
        Assert.HasCount(1, todayPlan.NeverMissTwiceHabits);
        Assert.AreEqual(buildHabit.Id, todayPlan.NeverMissTwiceHabits[0].Id);
        Assert.HasCount(1, todayPlan.Routines);
        Assert.HasCount(1, todayPlan.DueMilestones);

        var sosContext = await _client.GetFromJsonAsync<SosRescueContextDto>(
            $"/api/today/sos?habitId={buildHabit.Id}"
        );
        Assert.IsNotNull(sosContext);
        Assert.AreEqual("10-minute brisk walk", sosContext.MinimumViableTitle);
        Assert.IsTrue(sosContext.IsNeverMissTwiceActive);

        // 7. Offline Sync Batch with idempotent replay
        var mutationId = $"mut-{Guid.NewGuid():N}";
        var syncPayload = new OfflineSyncBatchRequest([
            new OfflineCheckInMutationRequest(
                ClientMutationId: mutationId,
                MutationType: "HabitLog",
                HabitId: buildHabit.Id,
                HabitLog: new RecordHabitLogRequest(
                    LocalDate: todayDate,
                    Status: HabitLogStatus.MinimumViable,
                    DurationSeconds: 600
                )
            ),
            new OfflineCheckInMutationRequest(
                ClientMutationId: $"chk-{Guid.NewGuid():N}",
                MutationType: "DailyCheckIn",
                DailyCheckIn: new UpsertDailyCheckInRequest(
                    LocalDate: todayDate,
                    MorningIntention: "Protect the morning walk",
                    MorningEnergyPulse: 4,
                    MorningMoodPulse: 4
                )
            ),
        ]);

        var firstSyncResp = await _client.PostAsJsonAsync("/api/today/offline-sync", syncPayload);
        Assert.AreEqual(HttpStatusCode.OK, firstSyncResp.StatusCode);
        var firstSync = await firstSyncResp.Content.ReadFromJsonAsync<OfflineSyncBatchResponse>();
        Assert.IsNotNull(firstSync);
        Assert.IsTrue(firstSync.Results.All(r => r.Succeeded && !r.WasDuplicate));

        // Replay identical batch -> idempotent duplicate flagged without failing
        var replaySyncResp = await _client.PostAsJsonAsync("/api/today/offline-sync", syncPayload);
        Assert.AreEqual(HttpStatusCode.OK, replaySyncResp.StatusCode);
        var replaySync = await replaySyncResp.Content.ReadFromJsonAsync<OfflineSyncBatchResponse>();
        Assert.IsNotNull(replaySync);
        Assert.IsTrue(replaySync.Results.All(r => r.Succeeded && r.WasDuplicate));

        // 8. Toggle milestone updates goal progress to 100%
        var toggleResp = await _client.PostAsync(
            $"/api/goals/milestones/{milestone.Id}/toggle",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, toggleResp.StatusCode);
        var reloadedGoal = await _client.GetFromJsonAsync<GoalDto>($"/api/goals/{goal.Id}");
        Assert.IsNotNull(reloadedGoal);
        Assert.AreEqual(100.0, reloadedGoal.ProgressPercent);
    }

    [TestMethod]
    public async Task CrossUserAccess_ReturnsForbiddenAcrossGoalsHabitsRoutinesAndAreas()
    {
        await RegisterAndAuthenticateAsync(_client, "owner_coach@example.com", "ownercoach");

        var areas = await _client.GetFromJsonAsync<List<LifeAreaDto>>("/api/life-areas");
        Assert.IsNotNull(areas);
        var areaId = areas[0].Id;

        var goalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest("Private Goal")
        );
        var goal = await goalResp.Content.ReadFromJsonAsync<GoalDto>();
        Assert.IsNotNull(goal);

        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest("Private Habit")
        );
        var habit = await habitResp.Content.ReadFromJsonAsync<HabitDto>();
        Assert.IsNotNull(habit);

        var routineResp = await _client.PostAsJsonAsync(
            "/api/routines",
            new UpsertRoutineStackRequest("Private Routine")
        );
        var routine = await routineResp.Content.ReadFromJsonAsync<RoutineStackDto>();
        Assert.IsNotNull(routine);

        using var otherClient = _factory.CreateClient();
        await RegisterAndAuthenticateAsync(otherClient, "other_coach@example.com", "othercoach");

        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await otherClient.GetAsync($"/api/goals/{goal.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await otherClient.GetAsync($"/api/habits/{habit.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await otherClient.PostAsJsonAsync(
                    $"/api/habits/{habit.Id}/logs",
                    new RecordHabitLogRequest(Status: HabitLogStatus.Full)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await otherClient.GetAsync($"/api/routines/{routine.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await otherClient.PutAsJsonAsync(
                    $"/api/life-areas/{areaId}",
                    new UpsertLifeAreaRequest("Hijacked")
                )
            ).StatusCode
        );
    }

    [TestMethod]
    public async Task Habits_MultiplePreferredWindows_PersistsAndValidatesRange()
    {
        await RegisterAndAuthenticateAsync(_client, "multiwin@example.com", "multiwinuser");

        var invalidResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Invalid Window Habit",
                PreferredWindows: [new HabitPreferredWindowDto("21:30", "21:00")]
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, invalidResp.StatusCode);

        var createResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Mobility & Breathwork",
                PreferredWindows:
                [
                    new HabitPreferredWindowDto("06:30", "08:00"),
                    new HabitPreferredWindowDto("21:00", "22:30"),
                ]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<HabitDto>();
        Assert.IsNotNull(created);
        Assert.AreEqual("06:30", created.PreferredWindowStartLocal);
        Assert.AreEqual("08:00", created.PreferredWindowEndLocal);
        Assert.HasCount(2, created.PreferredWindows);
        Assert.AreEqual("21:00", created.PreferredWindows[1].StartLocal);
        Assert.AreEqual("22:30", created.PreferredWindows[1].EndLocal);

        var reloadResp = await _client.GetAsync($"/api/habits/{created.Id}");
        Assert.AreEqual(HttpStatusCode.OK, reloadResp.StatusCode);
        var reloaded = await reloadResp.Content.ReadFromJsonAsync<HabitDto>();
        Assert.IsNotNull(reloaded);
        Assert.HasCount(2, reloaded.PreferredWindows);
        Assert.AreEqual("06:30", reloaded.PreferredWindows[0].StartLocal);
        Assert.AreEqual("22:30", reloaded.PreferredWindows[1].EndLocal);
    }

    [TestMethod]
    public async Task CreateHabit_AllowsExplicitNullBufferMinutes_DefaultsToZero()
    {
        await RegisterAndAuthenticateAsync(_client, "nullbuf@example.com", "nullbufuser");

        using var content = new StringContent(
            """
            {
              "title": "Nightly Prayer & Scripture Study",
              "kind": "Build",
              "cadenceType": "Daily",
              "estimatedMinutes": 5,
              "bufferMinutes": null,
              "autoScheduleEnabled": true
            }
            """,
            System.Text.Encoding.UTF8,
            "application/json"
        );

        var resp = await _client.PostAsync("/api/habits", content);
        Assert.AreEqual(HttpStatusCode.Created, resp.StatusCode);

        var created = await resp.Content.ReadFromJsonAsync<HabitDto>();
        Assert.IsNotNull(created);
        Assert.AreEqual("Nightly Prayer & Scripture Study", created.Title);
        Assert.AreEqual(0, created.BufferMinutes);
        Assert.AreEqual(5, created.EstimatedMinutes);
    }
}
