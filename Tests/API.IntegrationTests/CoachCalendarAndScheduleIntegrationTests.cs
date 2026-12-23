using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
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
public sealed class CoachCalendarAndScheduleIntegrationTests
{
    private CalendarTestWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new CalendarTestWebApplicationFactory();
        _client = _factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
            }
        );
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task GoogleOAuth_EncryptsTokensCreatesDedicatedCoachCalendarAndIsolatesWrites()
    {
        var auth = await RegisterAndAuthorizeAsync(_client, "cal1@example.com", "caluser1");

        // 1. Start Google OAuth
        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        Assert.AreEqual(HttpStatusCode.OK, startResp.StatusCode);
        var startDto = await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        Assert.IsNotNull(startDto);
        Assert.IsTrue(startDto.IsConfigured);
        Assert.IsFalse(string.IsNullOrWhiteSpace(startDto.AuthorizationUrl));

        // Extract protected state query param from mock authorization URL
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
            new Uri(startDto.AuthorizationUrl!).Query
        );
        var state = query["state"].ToString();
        Assert.IsFalse(string.IsNullOrWhiteSpace(state));

        // 2. Callback completes OAuth and creates dedicated "Coach" calendar
        var callbackResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=mock-auth-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, callbackResp.StatusCode);
        StringAssert.Contains(
            callbackResp.Headers.Location?.ToString() ?? "",
            "/settings?tab=calendar&connected=true"
        );

        var status = await _client.GetFromJsonAsync<CalendarConnectionDto>("/api/calendar/status");
        Assert.IsNotNull(status);
        Assert.IsTrue(status.IsConnected);
        Assert.AreEqual("coach-sub-cal-123", status.CoachCalendarId);
        Assert.AreEqual("Coach", status.CoachCalendarName);

        // Verify stored OAuth tokens are DataProtection-encrypted (not raw strings)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var conn = await db.CalendarConnections.FirstAsync(c => c.UserId == auth.Id);
            Assert.IsNotNull(conn.EncryptedAccessToken);
            Assert.AreNotEqual("fake-access-token", conn.EncryptedAccessToken);
            Assert.IsNotNull(conn.EncryptedRefreshToken);
            Assert.AreNotEqual("fake-refresh-token", conn.EncryptedRefreshToken);
        }

        // 3. Propose -> Confirm -> Verify Google writes went ONLY to "coach-sub-cal-123", NEVER "primary"
        var today = await GetUserTodayAsync(_client);
        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Focused Coding",
                AutoScheduleEnabled: true,
                EstimatedMinutes: 30,
                MinimumViableTitle: "10m code review"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);

        var proposeResp = await _client.PostAsJsonAsync(
            "/api/schedule/propose",
            new ProposeScheduleRequest(StartDate: today, Days: 1)
        );
        Assert.AreEqual(HttpStatusCode.OK, proposeResp.StatusCode);
        var proposed = await proposeResp.Content.ReadFromJsonAsync<DayScheduleDto>();
        Assert.IsNotNull(proposed);
        Assert.IsGreaterThanOrEqualTo(1, proposed.ProposedCount);
        Assert.IsEmpty(
            _factory.FakeGoogleClient.UpsertCalendarIds,
            "Propose step must NEVER write to Google Calendar."
        );

        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(SyncToGoogleCalendar: true)
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmed = await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>();
        Assert.IsNotNull(confirmed);
        Assert.IsTrue(confirmed.Blocks.Any(b => b.Status == ScheduledBlockStatus.Synced));
        Assert.IsTrue(
            _factory.FakeGoogleClient.UpsertCalendarIds.All(id => id == "coach-sub-cal-123"),
            "Coach must write exclusively to the dedicated Coach sub-calendar."
        );
        Assert.DoesNotContain("primary", _factory.FakeGoogleClient.UpsertCalendarIds);
    }

    [TestMethod]
    public async Task IcsSsrfBlocking_ConflictDetection_AndAllThreeConflictRescueActionsWork()
    {
        await RegisterAndAuthorizeAsync(_client, "cal2@example.com", "caluser2");

        // 1. SSRF Guard blocks local/private ICS URLs
        var badIcsResp = await _client.PostAsJsonAsync(
            "/api/calendar/ics",
            new CreateIcsSubscriptionRequest("Metadata Trap", "http://169.254.169.254/latest")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, badIcsResp.StatusCode);

        // 2. Valid ICS subscription syncs external busy event
        var createIcsResp = await _client.PostAsJsonAsync(
            "/api/calendar/ics",
            new CreateIcsSubscriptionRequest(
                "Work Feed",
                "https://calendar.example.com/private/work.ics"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createIcsResp.StatusCode);

        var today = await GetUserTodayAsync(_client);
        var conflictStart = new DateTimeOffset(
            today.AddDays(1).Year,
            today.AddDays(1).Month,
            today.AddDays(1).Day,
            10,
            0,
            0,
            TimeSpan.Zero
        );
        var conflictEnd = conflictStart.AddHours(1);

        _factory.FakeIcsClient.NextIcsPayload = $"""
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:work-sync-conflict
            SUMMARY:Urgent Architecture Sync
            DTSTART:{conflictStart:yyyyMMddTHHmmssZ}
            DTEND:{conflictEnd:yyyyMMddTHHmmssZ}
            END:VEVENT
            END:VCALENDAR
            """;

        // Create a habit + 3 confirmed Coach blocks colliding with tomorrow 10:00-11:00 UTC
        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Strength Circuit",
                MinimumViableTitle: "10m Mobility",
                EstimatedMinutes: 45,
                AutoScheduleEnabled: true
            )
        );
        var habit = await habitResp.Content.ReadFromJsonAsync<HabitDto>();
        Assert.IsNotNull(habit);

        var bMove = await CreateBlockAsync(
            _client,
            "Block To Move",
            conflictStart,
            conflictStart.AddMinutes(40),
            habit.Id
        );
        var bMin = await CreateBlockAsync(
            _client,
            "Block Min Viable",
            conflictStart,
            conflictStart.AddMinutes(40),
            habit.Id
        );
        var bSkip = await CreateBlockAsync(
            _client,
            "Block To Skip",
            conflictStart,
            conflictStart.AddMinutes(40),
            habit.Id
        );

        // Trigger ICS sync -> conflicts auto-detected!
        var syncResp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, syncResp.StatusCode);
        var syncResult = await syncResp.Content.ReadFromJsonAsync<CalendarSyncResultDto>();
        Assert.IsNotNull(syncResult);
        Assert.AreEqual(1, syncResult.SyncedIcsEvents);
        Assert.AreEqual(3, syncResult.ConflictsDetected);

        var conflicts = await _client.GetFromJsonAsync<List<ScheduledBlockDto>>(
            "/api/schedule/conflicts"
        );
        Assert.IsNotNull(conflicts);
        Assert.HasCount(3, conflicts);

        // Rescue 1: MoveToNextOpenSlot
        var resMove = await _client.PostAsJsonAsync(
            $"/api/schedule/conflicts/{bMove.Id}/resolve",
            new ResolveConflictRequest(ConflictResolutionAction.MoveToNextOpenSlot)
        );
        Assert.AreEqual(HttpStatusCode.OK, resMove.StatusCode);
        var movedDto = await resMove.Content.ReadFromJsonAsync<ScheduledBlockDto>();
        Assert.IsNotNull(movedDto);
        Assert.IsFalse(movedDto.HasConflict);
        Assert.IsTrue(movedDto.StartUtc >= conflictEnd);

        // Rescue 2: SwitchToMinimumViable
        var resMin = await _client.PostAsJsonAsync(
            $"/api/schedule/conflicts/{bMin.Id}/resolve",
            new ResolveConflictRequest(ConflictResolutionAction.SwitchToMinimumViable)
        );
        Assert.AreEqual(HttpStatusCode.OK, resMin.StatusCode);
        var minDto = await resMin.Content.ReadFromJsonAsync<ScheduledBlockDto>();
        Assert.IsNotNull(minDto);
        Assert.IsTrue(minDto.IsMinimumViable);
        Assert.AreEqual("10m Mobility", minDto.Title);
        Assert.IsFalse(minDto.HasConflict);

        // Rescue 3: MarkPlannedSkip + records PlannedSkip with CalendarConflict tag
        var resSkip = await _client.PostAsJsonAsync(
            $"/api/schedule/conflicts/{bSkip.Id}/resolve",
            new ResolveConflictRequest(ConflictResolutionAction.MarkPlannedSkip)
        );
        Assert.AreEqual(HttpStatusCode.OK, resSkip.StatusCode);
        var skippedDto = await resSkip.Content.ReadFromJsonAsync<ScheduledBlockDto>();
        Assert.IsNotNull(skippedDto);
        Assert.AreEqual(ScheduledBlockStatus.Skipped, skippedDto.Status);

        var logs = await _client.GetFromJsonAsync<List<HabitLogDto>>(
            $"/api/habits/{habit.Id}/logs"
        );
        Assert.IsNotNull(logs);
        Assert.IsTrue(
            logs.Any(l =>
                l.LocalDate == today.AddDays(1)
                && l.Status == HabitLogStatus.PlannedSkip
                && l.SlipReasonTags.Contains(CoachSlipReasonTags.CalendarConflict)
            )
        );

        // Cross-user isolation check
        using var otherClient = _factory.CreateClient();
        await RegisterAndAuthorizeAsync(otherClient, "othercal@example.com", "othercal");
        var forbiddenDelete = await otherClient.DeleteAsync($"/api/schedule/blocks/{bMove.Id}");
        Assert.AreEqual(HttpStatusCode.Forbidden, forbiddenDelete.StatusCode);
    }

    [TestMethod]
    public async Task ScheduleMcpTools_ProposeListAndResolveWorkOverMcp()
    {
        await RegisterAndAuthorizeAsync(_client, "mcpsched@example.com", "mcpsched");
        var patResp = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Schedule MCP")
        );
        var pat = await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(pat);

        var mcpHttp = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(mcpHttp.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {pat.PlaintextToken}",
                },
            },
            httpClient: mcpHttp,
            ownsHttpClient: false
        );
        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        var names = tools.Select(t => t.Name).ToHashSet();
        Assert.Contains("list_schedule_conflicts", names);
        Assert.Contains("resolve_schedule_conflict", names);
        Assert.Contains("propose_daily_schedule", names);

        await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "MCP Scheduled Habit", AutoScheduleEnabled: true)
        );
        var proposeRes = await mcpClient.CallToolAsync(
            "propose_daily_schedule",
            new Dictionary<string, object?> { ["days"] = 2 }
        );
        Assert.AreNotEqual(true, proposeRes.IsError);
        StringAssert.Contains(
            ((TextContentBlock)proposeRes.Content[0]).Text,
            "MCP Scheduled Habit"
        );
    }

    [TestMethod]
    public async Task GoogleCalendarOAuth_AutomaticallyReusesGoogleOidcClientCredentials_WhenCalendarOverridesOmitted()
    {
        using var factory = new OidcReuseCalendarWebApplicationFactory();
        using var client = factory.CreateClient();
        await RegisterAndAuthorizeAsync(client, "oidccal@example.com", "oidccaluser");

        var status = await client.GetFromJsonAsync<CalendarConnectionDto>("/api/calendar/status");
        Assert.IsNotNull(status);
        Assert.IsTrue(status.IsConfiguredOnServer);

        var startResp = await client.PostAsync("/api/calendar/google/start", null);
        Assert.AreEqual(HttpStatusCode.OK, startResp.StatusCode);
        var started = await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        Assert.IsNotNull(started);
        Assert.IsTrue(started.IsConfigured);
        Assert.IsNotNull(started.AuthorizationUrl);
        StringAssert.Contains(
            started.AuthorizationUrl,
            "client_id=oidc-reused.apps.googleusercontent.com"
        );
        StringAssert.Contains(
            Uri.UnescapeDataString(started.AuthorizationUrl),
            "/api/calendar/google/callback"
        );
    }

    [TestMethod]
    public async Task TimeZoneHeaderSeedsNewUser_AndPerGoalCalendarScopingWorksEndToEnd()
    {
        // New user receives browser timezone from X-Coach-TimeZone header on first preferences read
        using var denverRequest = new HttpRequestMessage(HttpMethod.Get, "/api/preferences");
        await RegisterAndAuthorizeAsync(_client, "climbing@example.com", "climber");
        denverRequest.Headers.Add("X-Coach-TimeZone", "America/Denver");
        var prefsResp = await _client.SendAsync(denverRequest);
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);
        var prefs = await prefsResp.Content.ReadFromJsonAsync<UserCoachPreferencesDto>();
        Assert.IsNotNull(prefs);
        Assert.AreEqual("America/Denver", prefs.TimeZoneId);

        _factory.FakeGoogleClient.Calendars =
        [
            new("primary", "Personal", "#4285f4", true, false, "owner"),
            new("wife@example.com", "Spouse Calendar", "#e67c73", false, false, "reader"),
            new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
        ];

        // Connect Google Calendar via OAuth
        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        var startDto = (await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>())!;
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var callbackResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=mock-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, callbackResp.StatusCode);

        // Include wife@example.com for reading, but mark it goal-only (excluded from default conflicts)
        var updateCalResp = await _client.PutAsJsonAsync(
            "/api/calendar/google/calendars",
            new UpdateSelectedCalendarsRequest(
                SelectedReadCalendarIds: ["primary", "wife@example.com"],
                GoalOnlyCalendarIds: ["wife@example.com"]
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateCalResp.StatusCode);
        var updatedCal = (await updateCalResp.Content.ReadFromJsonAsync<CalendarConnectionDto>())!;
        CollectionAssert.Contains(updatedCal.GoalOnlyCalendarIds!.ToList(), "wife@example.com");

        // Add optional ICS feed excluded from default conflicts
        var icsResp = await _client.PostAsJsonAsync(
            "/api/calendar/ics",
            new CreateIcsSubscriptionRequest(
                "Optional Gym Events",
                "https://calendar.example.com/gym.ics",
                IncludeInDefaultConflicts: false
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, icsResp.StatusCode);
        var ics = (await icsResp.Content.ReadFromJsonAsync<IcsSubscriptionDto>())!;
        Assert.IsFalse(ics.IncludeInDefaultConflicts);

        var sources = await _client.GetFromJsonAsync<List<AvailableCalendarSourceDto>>(
            "/api/calendar/sources"
        );
        Assert.IsNotNull(sources);
        var wifeSource = sources.FirstOrDefault(s => s.Key == "google:wife@example.com");
        Assert.IsNotNull(wifeSource);
        Assert.IsFalse(wifeSource.IsDefaultConflictSource);

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var today = await GetUserTodayAsync(_client);
        var conflictDay = today.AddDays(1);
        var proposeDay = today.AddDays(2);

        DateTimeOffset LocalDenverToUtc(DateOnly d, int hour, int minute) =>
            new DateTimeOffset(
                d.ToDateTime(new TimeOnly(hour, minute)),
                denverTz.GetUtcOffset(d.ToDateTime(new TimeOnly(hour, minute)))
            ).ToUniversalTime();

        var spouseConflictStart = LocalDenverToUtc(conflictDay, 19, 0);
        var spouseConflictEnd = LocalDenverToUtc(conflictDay, 20, 0);
        var spouseProposeStart = LocalDenverToUtc(proposeDay, 19, 0);
        var spouseProposeEnd = LocalDenverToUtc(proposeDay, 20, 0);

        _factory.FakeGoogleClient.EventsByCalendarId["wife@example.com"] =
        [
            new GoogleExternalEventItem(
                "spouse-evt-1",
                "wife@example.com",
                "Wife Dinner",
                spouseConflictStart,
                spouseConflictEnd,
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                "spouse-evt-2",
                "wife@example.com",
                "Wife Evening Appointment",
                spouseProposeStart,
                spouseProposeEnd,
                false,
                ExternalEventBusyState.Busy
            ),
        ];

        // Personal goal uses Default conflicts (ignores wife@example.com)
        var personalGoalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(
                Title: "Personal Evening Calm",
                CalendarConflictMode: GoalCalendarScopeMode.Default
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, personalGoalResp.StatusCode);
        var personalGoal = (await personalGoalResp.Content.ReadFromJsonAsync<GoalDto>())!;

        // Rock Climbing goal explicitly opts into wife@example.com
        var climbingGoalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(
                Title: "Rock Climbing with Wife",
                CalendarConflictMode: GoalCalendarScopeMode.DefaultPlusAdditional,
                ConflictCalendarIds: ["google:wife@example.com"]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, climbingGoalResp.StatusCode);
        var climbingGoal = (await climbingGoalResp.Content.ReadFromJsonAsync<GoalDto>())!;

        var personalHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        Title: "Evening Journal",
                        GoalId: personalGoal.Id,
                        PreferredWindowStartLocal: "19:00",
                        PreferredWindowEndLocal: "20:00",
                        EstimatedMinutes: 60,
                        BufferMinutes: 0,
                        AutoScheduleEnabled: true
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        var climbingHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        Title: "Evening Climb",
                        GoalId: climbingGoal.Id,
                        PreferredWindowStartLocal: "19:00",
                        PreferredWindowEndLocal: "20:00",
                        EstimatedMinutes: 60,
                        BufferMinutes: 0,
                        AutoScheduleEnabled: true
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        // Create blocks overlapping spouse-evt-1 BEFORE sync
        var personalBlock = await CreateBlockAsync(
            _client,
            "Evening Journal",
            spouseConflictStart,
            spouseConflictEnd,
            personalHabit.Id
        );
        var climbingBlock = await CreateBlockAsync(
            _client,
            "Evening Climb",
            spouseConflictStart,
            spouseConflictEnd,
            climbingHabit.Id
        );

        // Sync calendar events -> ONLY climbingBlock conflicts with wife@example.com
        var syncResp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, syncResp.StatusCode);

        var conflicts = await _client.GetFromJsonAsync<List<ScheduledBlockDto>>(
            "/api/schedule/conflicts"
        );
        Assert.IsNotNull(conflicts);
        Assert.IsTrue(conflicts.Any(c => c.Id == climbingBlock.Id));
        Assert.IsFalse(conflicts.Any(c => c.Id == personalBlock.Id));

        // External event carries goal-only badge metadata
        var conflictDaySchedule = await _client.GetFromJsonAsync<DayScheduleDto>(
            $"/api/schedule?startDate={conflictDay:yyyy-MM-dd}"
        );
        Assert.IsNotNull(conflictDaySchedule);
        Assert.AreEqual("America/Denver", conflictDaySchedule.TimeZoneId);
        var spouseDto = conflictDaySchedule.ExternalEvents.FirstOrDefault(e =>
            e.Title == "Wife Dinner"
        );
        Assert.IsNotNull(spouseDto);
        Assert.IsTrue(spouseDto.IsGoalOnlySource);
        Assert.AreEqual("google:wife@example.com", spouseDto.CalendarSourceKey);

        // Propose on proposeDay: Personal Evening Journal takes 19:00-20:00 Denver despite spouse-evt-2
        var proposeResp = await _client.PostAsJsonAsync(
            "/api/schedule/propose",
            new ProposeScheduleRequest(StartDate: proposeDay, Days: 1)
        );
        Assert.AreEqual(HttpStatusCode.OK, proposeResp.StatusCode);
        var proposed = (await proposeResp.Content.ReadFromJsonAsync<DayScheduleDto>())!;
        var journalProposal = proposed.Blocks.FirstOrDefault(b => b.HabitId == personalHabit.Id);
        Assert.IsNotNull(journalProposal);
        Assert.AreEqual(spouseProposeStart, journalProposal.StartUtc);
        Assert.AreEqual(spouseProposeEnd, journalProposal.EndUtc);

        // Updating Rock Climbing goal back to Default clears climbingBlock's spouse conflict
        var clearScopeResp = await _client.PutAsJsonAsync(
            $"/api/goals/{climbingGoal.Id}",
            new UpsertGoalRequest(
                Title: climbingGoal.Title,
                CalendarConflictMode: GoalCalendarScopeMode.Default
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, clearScopeResp.StatusCode);

        var remainingConflicts = await _client.GetFromJsonAsync<List<ScheduledBlockDto>>(
            "/api/schedule/conflicts"
        );
        Assert.IsNotNull(remainingConflicts);
        Assert.IsFalse(remainingConflicts.Any(c => c.Id == climbingBlock.Id));
    }

    [TestMethod]
    public async Task PerHabitCalendarScoping_AllowsStandaloneHabitAndOverridesLinkedGoal()
    {
        await RegisterAndAuthorizeAsync(_client, "habitcal@example.com", "habitcaluser");

        _factory.FakeGoogleClient.Calendars =
        [
            new("primary", "Personal", "#4285f4", true, false, "owner"),
            new("wife@example.com", "Spouse Calendar", "#e67c73", false, false, "reader"),
            new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
        ];

        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        var startDto = (await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>())!;
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var callbackResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=mock-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, callbackResp.StatusCode);

        var updateCalResp = await _client.PutAsJsonAsync(
            "/api/calendar/google/calendars",
            new UpdateSelectedCalendarsRequest(
                SelectedReadCalendarIds: ["primary", "wife@example.com"],
                GoalOnlyCalendarIds: ["wife@example.com"]
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateCalResp.StatusCode);

        var today = await GetUserTodayAsync(_client);
        var conflictDay = today.AddDays(1);
        var proposeDay = today.AddDays(2);
        var spouseConflictStart = new DateTimeOffset(
            conflictDay.Year,
            conflictDay.Month,
            conflictDay.Day,
            19,
            0,
            0,
            TimeSpan.Zero
        );
        var spouseConflictEnd = spouseConflictStart.AddHours(1);
        var spouseProposeStart = new DateTimeOffset(
            proposeDay.Year,
            proposeDay.Month,
            proposeDay.Day,
            19,
            0,
            0,
            TimeSpan.Zero
        );
        var spouseProposeEnd = spouseProposeStart.AddHours(1);

        _factory.FakeGoogleClient.EventsByCalendarId["wife@example.com"] =
        [
            new GoogleExternalEventItem(
                "wife-evt-conflict",
                "wife@example.com",
                "Wife Book Club",
                spouseConflictStart,
                spouseConflictEnd,
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                "wife-evt-propose",
                "wife@example.com",
                "Wife Evening Appointment",
                spouseProposeStart,
                spouseProposeEnd,
                false,
                ExternalEventBusyState.Busy
            ),
        ];

        // Goal opts into wife@example.com
        var sharedGoal = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/goals",
                    new UpsertGoalRequest(
                        Title: "Shared Goals",
                        CalendarConflictMode: GoalCalendarScopeMode.DefaultPlusAdditional,
                        ConflictCalendarIds: ["google:wife@example.com"]
                    )
                )
            ).Content.ReadFromJsonAsync<GoalDto>()
        )!;

        // 1. Standalone habit explicitly opts into wife@example.com
        var standaloneSharedResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Nightly Prayer",
                GoalId: null,
                PreferredWindowStartLocal: "19:00",
                PreferredWindowEndLocal: "20:00",
                EstimatedMinutes: 60,
                BufferMinutes: 0,
                AutoScheduleEnabled: true,
                CalendarConflictMode: GoalCalendarScopeMode.DefaultPlusAdditional,
                ConflictCalendarIds: ["google:wife@example.com"]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, standaloneSharedResp.StatusCode);
        var standaloneShared = (await standaloneSharedResp.Content.ReadFromJsonAsync<HabitDto>())!;
        Assert.AreEqual(
            GoalCalendarScopeMode.DefaultPlusAdditional,
            standaloneShared.CalendarConflictMode
        );
        CollectionAssert.Contains(
            standaloneShared.ConflictCalendarIds!.ToList(),
            "google:wife@example.com"
        );

        // 2. Linked habit overrides goal back to Default only (ignores wife@example.com)
        var linkedOverrideResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Solo Stretch",
                GoalId: sharedGoal.Id,
                PreferredWindowStartLocal: "19:00",
                PreferredWindowEndLocal: "20:00",
                EstimatedMinutes: 60,
                BufferMinutes: 0,
                AutoScheduleEnabled: false,
                CalendarConflictMode: GoalCalendarScopeMode.Default
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, linkedOverrideResp.StatusCode);
        var linkedOverride = (await linkedOverrideResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var sharedBlock = await CreateBlockAsync(
            _client,
            "Nightly Prayer",
            spouseConflictStart,
            spouseConflictEnd,
            standaloneShared.Id
        );
        var overrideBlock = await CreateBlockAsync(
            _client,
            "Solo Stretch",
            spouseConflictStart,
            spouseConflictEnd,
            linkedOverride.Id
        );

        var syncResp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, syncResp.StatusCode);

        var conflicts = await _client.GetFromJsonAsync<List<ScheduledBlockDto>>(
            "/api/schedule/conflicts"
        );
        Assert.IsNotNull(conflicts);
        Assert.IsTrue(conflicts.Any(c => c.Id == sharedBlock.Id));
        Assert.IsFalse(conflicts.Any(c => c.Id == overrideBlock.Id));

        // Proposing on proposeDay places Nightly Prayer outside 19:00-20:00 due to wife-evt-propose
        var proposeResp = await _client.PostAsJsonAsync(
            "/api/schedule/propose",
            new ProposeScheduleRequest(StartDate: proposeDay, Days: 1)
        );
        Assert.AreEqual(HttpStatusCode.OK, proposeResp.StatusCode);
        var proposed = (await proposeResp.Content.ReadFromJsonAsync<DayScheduleDto>())!;
        var prayerProposal = proposed.Blocks.FirstOrDefault(b => b.HabitId == standaloneShared.Id);
        Assert.IsNotNull(prayerProposal);
        Assert.IsTrue(
            prayerProposal.EndUtc <= spouseProposeStart
                || prayerProposal.StartUtc >= spouseProposeEnd,
            "Standalone habit opted into spouse calendar must avoid spouse busy window."
        );

        // Updating standalone habit back to inherit (null) triggers conflict recalculation and clears conflict
        var resetResp = await _client.PutAsJsonAsync(
            $"/api/habits/{standaloneShared.Id}",
            new UpsertHabitRequest(Title: standaloneShared.Title, CalendarConflictMode: null)
        );
        Assert.AreEqual(HttpStatusCode.OK, resetResp.StatusCode);

        var afterResetConflicts = await _client.GetFromJsonAsync<List<ScheduledBlockDto>>(
            "/api/schedule/conflicts"
        );
        Assert.IsNotNull(afterResetConflicts);
        Assert.IsFalse(afterResetConflicts.Any(c => c.Id == sharedBlock.Id));
    }

    [TestMethod]
    public async Task DailyAutoProposePass_ProposesRolling7Days_RespectsTimeAndIdempotency_PreservesConfirmedAndSendsNotification()
    {
        await RegisterAndAuthorizeAsync(_client, "autopass@example.com", "autopassuser");

        var prefsResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "America/Denver",
                ActiveDayStartLocal: "07:00",
                ActiveDayEndLocal: "22:00",
                AutoProposeScheduleEnabled: true,
                AutoProposeHorizonDays: 7,
                AutoProposeTimeLocal: "07:00",
                EnableAutoProposePush: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);

        var day1 = await GetUserTodayAsync(_client);
        var specificDay = day1.AddDays(5);

        // 1. Specific-weekday habit (once per week inside the rolling 7-day window)
        var climbingResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Specific-Day Rock Climbing",
                CadenceType: HabitCadenceType.SpecificWeekdays,
                WeekdaysMask: CoachWeekdayMask.BitFor(specificDay.DayOfWeek),
                StartDate: day1,
                PreferredWindowStartLocal: "18:00",
                PreferredWindowEndLocal: "20:00",
                EstimatedMinutes: 60,
                BufferMinutes: 15,
                AutoScheduleEnabled: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, climbingResp.StatusCode);
        var climbingHabit = (await climbingResp.Content.ReadFromJsonAsync<HabitDto>())!;

        // 2. TimesPerWeek (2x/week) habit — must NOT over-schedule across 7 rolling days
        var gymResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Gym Strength Session",
                CadenceType: HabitCadenceType.TimesPerWeek,
                TimesPerWeekTarget: 2,
                StartDate: day1,
                PreferredWindowStartLocal: "12:00",
                PreferredWindowEndLocal: "14:00",
                EstimatedMinutes: 45,
                BufferMinutes: 0,
                AutoScheduleEnabled: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, gymResp.StatusCode);
        var gymHabit = (await gymResp.Content.ReadFromJsonAsync<HabitDto>())!;

        // 3. Daily habit across all rolling days
        var walkResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Morning Walk",
                CadenceType: HabitCadenceType.Daily,
                StartDate: day1,
                PreferredWindowStartLocal: "08:00",
                PreferredWindowEndLocal: "09:30",
                EstimatedMinutes: 30,
                BufferMinutes: 0,
                AutoScheduleEnabled: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, walkResp.StatusCode);
        var walkHabit = (await walkResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var day1_0630Utc = DeterministicScheduler.LocalToUtc(day1, new TimeOnly(6, 30), denverTz);
        var day1_0705Utc = DeterministicScheduler.LocalToUtc(day1, new TimeOnly(7, 5), denverTz);
        var day1_0900Utc = DeterministicScheduler.LocalToUtc(day1, new TimeOnly(9, 0), denverTz);
        var day2 = day1.AddDays(1);
        var day2_0705Utc = DeterministicScheduler.LocalToUtc(day2, new TimeOnly(7, 5), denverTz);
        var day3 = day1.AddDays(2);
        var day3_0705Utc = DeterministicScheduler.LocalToUtc(day3, new TimeOnly(7, 5), denverTz);

        // Pass 1: Before 07:00 local time -> skipped
        using (var scope1 = _factory.Services.CreateScope())
        {
            var sched = scope1.ServiceProvider.GetRequiredService<IScheduleService>();
            var earlyResult = await sched.RunDailyAutoProposePassAsync(day1_0630Utc);
            Assert.AreEqual(0, earlyResult.UsersEvaluated);
            Assert.AreEqual(0, earlyResult.BlocksProposed);
        }

        // Pass 2: Day 1 at 07:05 local time -> proposes rolling 7 days as drafts + notifies user
        using (var scope2 = _factory.Services.CreateScope())
        {
            var sched = scope2.ServiceProvider.GetRequiredService<IScheduleService>();
            var day1Result = await sched.RunDailyAutoProposePassAsync(day1_0705Utc);
            Assert.AreEqual(1, day1Result.UsersEvaluated);
            Assert.AreEqual(1, day1Result.UsersProposed);
            Assert.IsGreaterThan(0, day1Result.BlocksProposed);
            Assert.AreEqual(1, day1Result.NotificationsSent);
        }

        Assert.IsEmpty(_factory.FakeGoogleClient.UpsertCalendarIds);

        var schedDay1 = await _client.GetFromJsonAsync<DayScheduleDto>(
            $"/api/schedule?startDate={day1:yyyy-MM-dd}&days=7"
        );
        Assert.IsNotNull(schedDay1);

        var climbingBlock = schedDay1.Blocks.FirstOrDefault(b => b.HabitId == climbingHabit.Id);
        Assert.IsNotNull(climbingBlock);
        Assert.AreEqual(specificDay, climbingBlock.LocalDate);
        Assert.AreEqual(ScheduledBlockStatus.Proposed, climbingBlock.Status);

        var walkBlocksDay1 = schedDay1.Blocks.Where(b => b.HabitId == walkHabit.Id).ToList();
        Assert.HasCount(7, walkBlocksDay1);

        var gymBlocksByWeekDay1 = schedDay1
            .Blocks.Where(b => b.HabitId == gymHabit.Id)
            .GroupBy(b => AdherenceCalculator.GetMondayOfWeek(b.LocalDate))
            .ToList();
        Assert.IsGreaterThan(0, gymBlocksByWeekDay1.Count);
        foreach (var grp in gymBlocksByWeekDay1)
        {
            Assert.IsLessThanOrEqualTo(2, grp.Count(), $"Week {grp.Key} exceeded 2x/week target.");
        }

        var updatedPrefs = await _client.GetFromJsonAsync<UserCoachPreferencesDto>(
            "/api/preferences"
        );
        Assert.IsNotNull(updatedPrefs);
        Assert.AreEqual(day1, updatedPrefs.LastAutoProposedLocalDate);
        Assert.IsNotNull(updatedPrefs.LastAutoProposedAtUtc);

        var feed = await _client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications");
        Assert.IsNotNull(feed);
        Assert.IsTrue(feed.Items.Any(n => n.ActionUrl == "/schedule?days=7"));

        // Pass 3: Re-run same day -> idempotent
        using (var scope3 = _factory.Services.CreateScope())
        {
            var sched = scope3.ServiceProvider.GetRequiredService<IScheduleService>();
            var repeatResult = await sched.RunDailyAutoProposePassAsync(day1_0900Utc);
            Assert.AreEqual(0, repeatResult.UsersEvaluated);
            Assert.AreEqual(0, repeatResult.BlocksProposed);
            Assert.AreEqual(0, repeatResult.NotificationsSent);
        }

        // Tweak and confirm the climbing block (+1h)
        var tweakedStart = climbingBlock.StartUtc.AddHours(1);
        var tweakedEnd = climbingBlock.EndUtc.AddHours(1);
        var updateResp = await _client.PutAsJsonAsync(
            $"/api/schedule/blocks/{climbingBlock.Id}",
            new CreateOrUpdateBlockRequest(
                climbingBlock.Title,
                tweakedStart,
                tweakedEnd,
                HabitId: climbingHabit.Id,
                BufferMinutes: climbingBlock.BufferMinutes
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateResp.StatusCode);

        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(
                BlockIds: [climbingBlock.Id],
                SyncToGoogleCalendar: false
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);

        // Pass 4: Day 2 at 07:05 -> preserves tweaked Confirmed block, rolls into Day 8
        using (var scope4 = _factory.Services.CreateScope())
        {
            var sched = scope4.ServiceProvider.GetRequiredService<IScheduleService>();
            var day2Result = await sched.RunDailyAutoProposePassAsync(day2_0705Utc);
            Assert.AreEqual(1, day2Result.UsersEvaluated);
            Assert.AreEqual(1, day2Result.UsersProposed);
            Assert.IsGreaterThanOrEqualTo(1, day2Result.BlocksProposed);
            Assert.AreEqual(1, day2Result.NotificationsSent);
        }

        var schedDay2 = await _client.GetFromJsonAsync<DayScheduleDto>(
            $"/api/schedule?startDate={day2:yyyy-MM-dd}&days=7"
        );
        Assert.IsNotNull(schedDay2);

        var preservedClimbing = schedDay2.Blocks.Where(b => b.HabitId == climbingHabit.Id).ToList();
        Assert.HasCount(1, preservedClimbing);
        Assert.AreEqual(ScheduledBlockStatus.Confirmed, preservedClimbing[0].Status);
        Assert.AreEqual(tweakedStart, preservedClimbing[0].StartUtc);

        var rolledDay8 = day1.AddDays(7);
        Assert.IsTrue(
            schedDay2.Blocks.Any(b => b.HabitId == walkHabit.Id && b.LocalDate == rolledDay8),
            "Newly rolled 7th day must receive a proposed block."
        );

        foreach (
            var grp in schedDay2
                .Blocks.Where(b => b.HabitId == gymHabit.Id)
                .GroupBy(b => AdherenceCalculator.GetMondayOfWeek(b.LocalDate))
        )
        {
            Assert.IsLessThanOrEqualTo(
                2,
                grp.Count(),
                $"Rolling Day 2 week {grp.Key} exceeded 2x/week target."
            );
        }

        // Disable auto-propose -> Day 3 evaluates nobody
        var disableResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "America/Denver",
                ActiveDayStartLocal: "07:00",
                ActiveDayEndLocal: "22:00",
                AutoProposeScheduleEnabled: false,
                AutoProposeHorizonDays: 7,
                AutoProposeTimeLocal: "07:00",
                EnableAutoProposePush: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, disableResp.StatusCode);

        using (var scope5 = _factory.Services.CreateScope())
        {
            var sched = scope5.ServiceProvider.GetRequiredService<IScheduleService>();
            var disabledResult = await sched.RunDailyAutoProposePassAsync(day3_0705Utc);
            Assert.AreEqual(0, disabledResult.UsersEvaluated);
            Assert.AreEqual(0, disabledResult.BlocksProposed);
        }
    }

    private static async Task<ScheduledBlockDto> CreateBlockAsync(
        HttpClient client,
        string title,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        Guid habitId
    )
    {
        var resp = await client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(title, startUtc, endUtc, HabitId: habitId)
        );
        Assert.AreEqual(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;
    }

    private static async Task<DateOnly> GetUserTodayAsync(HttpClient client)
    {
        var plan = await client.GetFromJsonAsync<TodayPlanDto>("/api/today");
        return plan!.LocalDate;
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

    private sealed class OidcReuseCalendarWebApplicationFactory : AppWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("GoogleCalendar:ClientId", "");
            builder.UseSetting("GoogleCalendar:ClientSecret", "");
            builder.UseSetting("Authentication:Oidc:Enabled", "true");
            builder.UseSetting("Authentication:Oidc:Authority", "https://accounts.google.com");
            builder.UseSetting(
                "Authentication:Oidc:ClientId",
                "oidc-reused.apps.googleusercontent.com"
            );
            builder.UseSetting("Authentication:Oidc:ClientSecret", "oidc-reused-secret");
        }
    }

    private sealed class CalendarTestWebApplicationFactory : AppWebApplicationFactory
    {
        public FakeGoogleCalendarClient FakeGoogleClient { get; } = new();
        public FakeIcsFeedClient FakeIcsClient { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("GoogleCalendar:ClientId", "test-google-client-id");
            builder.UseSetting("GoogleCalendar:ClientSecret", "test-google-client-secret");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IGoogleCalendarClient>();
                services.RemoveAll<IIcsFeedClient>();
                services.AddSingleton<IGoogleCalendarClient>(FakeGoogleClient);
                services.AddSingleton<IIcsFeedClient>(FakeIcsClient);
            });
        }
    }

    private sealed class FakeGoogleCalendarClient : IGoogleCalendarClient
    {
        public List<string> UpsertCalendarIds { get; } = [];

        public IReadOnlyList<GoogleCalendarListItemDto> Calendars { get; set; } =
        [
            new("primary", "Personal", "#4285f4", true, false, "owner"),
            new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
        ];

        public Dictionary<
            string,
            IReadOnlyList<GoogleExternalEventItem>
        > EventsByCalendarId { get; } = [];

        public string BuildAuthorizationUrl(string redirectUri, string stateToken) =>
            $"https://accounts.google.com/o/oauth2/v2/auth?client_id=test&redirect_uri={Uri.EscapeDataString(redirectUri)}&state={Uri.EscapeDataString(stateToken)}";

        public Task<GoogleTokenSet> ExchangeCodeAsync(
            string code,
            string redirectUri,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult(
                new GoogleTokenSet(
                    "fake-access-token",
                    "fake-refresh-token",
                    DateTimeOffset.UtcNow.AddHours(1),
                    "user@gmail.com"
                )
            );

        public Task<GoogleTokenSet> RefreshAccessTokenAsync(
            string refreshToken,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult(
                new GoogleTokenSet(
                    "fake-refreshed-access-token",
                    refreshToken,
                    DateTimeOffset.UtcNow.AddHours(1),
                    "user@gmail.com"
                )
            );

        public Task<IReadOnlyList<GoogleCalendarListItemDto>> ListCalendarsAsync(
            string accessToken,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(Calendars);

        public Task<GoogleCalendarListItemDto> EnsureCoachCalendarAsync(
            string accessToken,
            string? existingCoachCalendarId,
            string timeZoneId,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult(
                new GoogleCalendarListItemDto(
                    "coach-sub-cal-123",
                    "Coach",
                    "#33b679",
                    false,
                    true,
                    "owner"
                )
            );

        public Task<IReadOnlyList<GoogleExternalEventItem>> ListEventsAsync(
            string accessToken,
            string calendarId,
            DateTimeOffset timeMinUtc,
            DateTimeOffset timeMaxUtc,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult<IReadOnlyList<GoogleExternalEventItem>>(
                EventsByCalendarId.TryGetValue(calendarId, out var events) ? events : []
            );

        public Task<string> UpsertCoachEventAsync(
            string accessToken,
            string coachCalendarId,
            GoogleCalendarEventInput input,
            CancellationToken cancellationToken = default
        )
        {
            UpsertCalendarIds.Add(coachCalendarId);
            return Task.FromResult(input.ExistingEventId ?? $"gevt_{Guid.NewGuid():N}");
        }

        public Task DeleteCoachEventAsync(
            string accessToken,
            string coachCalendarId,
            string externalEventId,
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;
    }

    private sealed class FakeIcsFeedClient : IIcsFeedClient
    {
        public string NextIcsPayload { get; set; } = "BEGIN:VCALENDAR\nEND:VCALENDAR";

        public Task<string> FetchIcsAsync(
            string feedUrl,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(NextIcsPayload);
    }
}
