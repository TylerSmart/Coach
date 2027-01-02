using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Core.Scheduling;
using App.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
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

    [TestMethod]
    public async Task RenamingGoalMilestoneHabitOrRoutine_UpdatesScheduledBlocksAndSyncsTitlesToGoogleCalendar()
    {
        var auth = await RegisterAndAuthorizeAsync(_client, "rename@example.com", "renameuser");

        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        Assert.AreEqual(HttpStatusCode.OK, startResp.StatusCode);
        var startDto = await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto!.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var cbResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=rename-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, cbResp.StatusCode);

        var goalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(Title: "Summit Peak")
        );
        Assert.AreEqual(HttpStatusCode.Created, goalResp.StatusCode);
        var goal = (await goalResp.Content.ReadFromJsonAsync<GoalDto>())!;

        var msResp = await _client.PostAsJsonAsync(
            $"/api/goals/{goal.Id}/milestones",
            new UpsertGoalMilestoneRequest(Title: "Buy Harness", EstimatedMinutes: 30)
        );
        Assert.AreEqual(HttpStatusCode.Created, msResp.StatusCode);
        var milestone = (await msResp.Content.ReadFromJsonAsync<GoalMilestoneDto>())!;

        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Morning Stretch",
                MinimumViableTitle: "2m Stretch",
                EstimatedMinutes: 25
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var routineResp = await _client.PostAsJsonAsync(
            "/api/routines",
            new UpsertRoutineStackRequest(Name: "Evening Wind Down")
        );
        Assert.AreEqual(HttpStatusCode.Created, routineResp.StatusCode);
        var routine = (await routineResp.Content.ReadFromJsonAsync<RoutineStackDto>())!;

        var today = await GetUserTodayAsync(_client);
        var dayStart = new DateTimeOffset(
            today.Year,
            today.Month,
            today.Day,
            9,
            0,
            0,
            TimeSpan.Zero
        );

        var msBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Summit Peak: Buy Harness",
                dayStart,
                dayStart.AddMinutes(30),
                GoalMilestoneId: milestone.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, msBlockResp.StatusCode);
        var msBlock = (await msBlockResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;

        var habitBlock = await CreateBlockAsync(
            _client,
            "Morning Stretch",
            dayStart.AddHours(1),
            dayStart.AddHours(1).AddMinutes(25),
            habit.Id
        );

        var minViableResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "2m Stretch",
                dayStart.AddHours(2),
                dayStart.AddHours(2).AddMinutes(10),
                HabitId: habit.Id,
                IsMinimumViable: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, minViableResp.StatusCode);
        var minViableBlock = (await minViableResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;

        var customTitleBlock = await CreateBlockAsync(
            _client,
            "Custom Rehab Note",
            dayStart.AddHours(3),
            dayStart.AddHours(3).AddMinutes(20),
            habit.Id
        );

        var completedBlock = await CreateBlockAsync(
            _client,
            "Morning Stretch",
            dayStart.AddHours(4),
            dayStart.AddHours(4).AddMinutes(25),
            habit.Id
        );

        var routineBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Evening Wind Down",
                dayStart.AddHours(5),
                dayStart.AddHours(5).AddMinutes(20),
                RoutineStackId: routine.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, routineBlockResp.StatusCode);
        var routineBlock = (await routineBlockResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;

        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(
                BlockIds:
                [
                    msBlock.Id,
                    habitBlock.Id,
                    minViableBlock.Id,
                    customTitleBlock.Id,
                    completedBlock.Id,
                    routineBlock.Id,
                ],
                SyncToGoogleCalendar: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmedSchedule = (await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>())!;
        Assert.IsTrue(
            confirmedSchedule.Blocks.All(b => !string.IsNullOrWhiteSpace(b.ExternalGoogleEventId))
        );

        var syncedCompletedBlock = confirmedSchedule.Blocks.First(b => b.Id == completedBlock.Id);
        var syncedMsBlock = confirmedSchedule.Blocks.First(b => b.Id == msBlock.Id);

        using (var completeScope = _factory.Services.CreateScope())
        {
            var db = completeScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.ScheduledBlocks.FirstAsync(b =>
                b.UserId == auth.Id && b.Id == completedBlock.Id
            );
            entity.Status = ScheduledBlockStatus.Completed;
            await db.SaveChangesAsync();
        }

        _factory.FakeGoogleClient.UpsertedEvents.Clear();

        // 1. Rename Goal -> milestone block renames and syncs to Google Calendar
        var renameGoalResp = await _client.PutAsJsonAsync(
            $"/api/goals/{goal.Id}",
            new UpsertGoalRequest(Title: "Outdoor Climbing")
        );
        Assert.AreEqual(HttpStatusCode.OK, renameGoalResp.StatusCode);

        // 2. Rename Milestone -> milestone block renames again and syncs
        var renameMsResp = await _client.PutAsJsonAsync(
            $"/api/goals/{goal.Id}/milestones/{milestone.Id}",
            new UpsertGoalMilestoneRequest(Title: "Order Quickdraws", EstimatedMinutes: 30)
        );
        Assert.AreEqual(HttpStatusCode.OK, renameMsResp.StatusCode);

        // 3. Rename Habit + MinimumViableTitle -> standard + min-viable active blocks rename; custom & completed untouched
        var renameHabitResp = await _client.PutAsJsonAsync(
            $"/api/habits/{habit.Id}",
            new UpsertHabitRequest(
                Title: "Mobility Flow",
                MinimumViableTitle: "3m Mobility",
                EstimatedMinutes: 25
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, renameHabitResp.StatusCode);

        // 4. Rename Routine -> routine block renames and syncs
        var renameRoutineResp = await _client.PutAsJsonAsync(
            $"/api/routines/{routine.Id}",
            new UpsertRoutineStackRequest(Name: "Shutdown Ritual")
        );
        Assert.AreEqual(HttpStatusCode.OK, renameRoutineResp.StatusCode);

        var afterRenames = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            "Outdoor Climbing: Order Quickdraws",
            afterRenames.Blocks.First(b => b.Id == msBlock.Id).Title
        );
        Assert.AreEqual(
            "Mobility Flow",
            afterRenames.Blocks.First(b => b.Id == habitBlock.Id).Title
        );
        Assert.AreEqual(
            "3m Mobility",
            afterRenames.Blocks.First(b => b.Id == minViableBlock.Id).Title
        );
        Assert.AreEqual(
            "Custom Rehab Note",
            afterRenames.Blocks.First(b => b.Id == customTitleBlock.Id).Title
        );
        Assert.AreEqual(
            "Morning Stretch",
            afterRenames.Blocks.First(b => b.Id == completedBlock.Id).Title
        );
        Assert.AreEqual(
            "Shutdown Ritual",
            afterRenames.Blocks.First(b => b.Id == routineBlock.Id).Title
        );

        var upsertedSummaries = _factory
            .FakeGoogleClient.UpsertedEvents.Select(u => u.Input.Summary)
            .ToList();
        CollectionAssert.Contains(upsertedSummaries, "Outdoor Climbing: Buy Harness");
        CollectionAssert.Contains(upsertedSummaries, "Outdoor Climbing: Order Quickdraws");
        CollectionAssert.Contains(upsertedSummaries, "Mobility Flow");
        CollectionAssert.Contains(upsertedSummaries, "3m Mobility");
        CollectionAssert.Contains(upsertedSummaries, "Shutdown Ritual");
        Assert.DoesNotContain("Custom Rehab Note", upsertedSummaries);
        Assert.IsFalse(
            _factory.FakeGoogleClient.UpsertedEvents.Any(u =>
                u.Input.ExistingEventId == syncedCompletedBlock.ExternalGoogleEventId
            )
        );

        // 5. Simulate stale event titles left in Google Calendar -> /api/calendar/sync repairs active block titles only
        _factory.FakeGoogleClient.EventsByCalendarId["coach-sub-cal-123"] =
        [
            new GoogleExternalEventItem(
                syncedMsBlock.ExternalGoogleEventId!,
                "coach-sub-cal-123",
                "Summit Peak: Buy Harness",
                dayStart,
                dayStart.AddMinutes(30),
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                syncedCompletedBlock.ExternalGoogleEventId!,
                "coach-sub-cal-123",
                "Morning Stretch",
                dayStart.AddHours(4),
                dayStart.AddHours(4).AddMinutes(25),
                false,
                ExternalEventBusyState.Busy
            ),
        ];
        _factory.FakeGoogleClient.UpsertedEvents.Clear();

        var repairSyncResp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, repairSyncResp.StatusCode);

        Assert.HasCount(1, _factory.FakeGoogleClient.UpsertedEvents);
        Assert.AreEqual(
            syncedMsBlock.ExternalGoogleEventId,
            _factory.FakeGoogleClient.UpsertedEvents[0].Input.ExistingEventId
        );
        Assert.AreEqual(
            "Outdoor Climbing: Order Quickdraws",
            _factory.FakeGoogleClient.UpsertedEvents[0].Input.Summary
        );

        var postSyncSchedule = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        var syncedMsExternal = postSyncSchedule.ExternalEvents.FirstOrDefault(e =>
            e.IsCoachOwned && e.Title == "Outdoor Climbing: Order Quickdraws"
        );
        Assert.IsNotNull(syncedMsExternal);
    }

    [TestMethod]
    public async Task OverdueBlockReminders_CompleteAndSmartReschedule_WorkForDailyAndWeeklyItems()
    {
        var auth = await RegisterAndAuthorizeAsync(_client, "overdue@example.com", "overdueuser");

        // Connect Google OAuth so reschedule updates Google Calendar event
        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        Assert.AreEqual(HttpStatusCode.OK, startResp.StatusCode);
        var startDto = await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto!.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var cbResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=overdue-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, cbResp.StatusCode);

        var prefsResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "UTC",
                ActiveDayStartLocal: "07:00",
                ActiveDayEndLocal: "22:00",
                QuietHoursStartLocal: "23:00",
                QuietHoursEndLocal: "06:00",
                EnableOverdueBlockReminders: true,
                OverdueBlockGraceMinutes: 30
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);
        var prefs = (await prefsResp.Content.ReadFromJsonAsync<UserCoachPreferencesDto>())!;
        Assert.IsTrue(prefs.EnableOverdueBlockReminders);
        Assert.AreEqual(30, prefs.OverdueBlockGraceMinutes);

        // Create habits & goal milestone
        var dailyHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Evening Reading",
                CadenceType: HabitCadenceType.Daily,
                EstimatedMinutes: 30,
                PreferredWindowStartLocal: "19:00",
                PreferredWindowEndLocal: "21:00"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, dailyHabitResp.StatusCode);
        var dailyHabit = (await dailyHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var weeklyHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Strength Training",
                CadenceType: HabitCadenceType.TimesPerWeek,
                TimesPerWeekTarget: 2,
                EstimatedMinutes: 45,
                PreferredWindowStartLocal: "18:00",
                PreferredWindowEndLocal: "20:00"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, weeklyHabitResp.StatusCode);
        var weeklyHabit = (await weeklyHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var mutedHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Muted Stretch",
                CadenceType: HabitCadenceType.Daily,
                EstimatedMinutes: 15,
                IsMutedForPush: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, mutedHabitResp.StatusCode);
        var mutedHabit = (await mutedHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var reconciledHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Pre-logged Breathwork",
                CadenceType: HabitCadenceType.Daily,
                EstimatedMinutes: 15
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, reconciledHabitResp.StatusCode);
        var reconciledHabit = (await reconciledHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var graceHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Grace Check",
                CadenceType: HabitCadenceType.Daily,
                EstimatedMinutes: 15
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, graceHabitResp.StatusCode);
        var graceHabit = (await graceHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var goalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(Title: "Read Philosophy")
        );
        Assert.AreEqual(HttpStatusCode.Created, goalResp.StatusCode);
        var goal = (await goalResp.Content.ReadFromJsonAsync<GoalDto>())!;

        var msResp = await _client.PostAsJsonAsync(
            $"/api/goals/{goal.Id}/milestones",
            new UpsertGoalMilestoneRequest(Title: "Finish Chapter 1", EstimatedMinutes: 30)
        );
        Assert.AreEqual(HttpStatusCode.Created, msResp.StatusCode);
        var milestone = (await msResp.Content.ReadFromJsonAsync<GoalMilestoneDto>())!;

        var today = await GetUserTodayAsync(_client);
        var nowUtc = new DateTimeOffset(
            today.Year,
            today.Month,
            today.Day,
            12,
            0,
            0,
            TimeSpan.Zero
        );

        // Overdue confirmed blocks (60m and 45m overdue > 30m grace)
        var dailyBlock = await CreateBlockAsync(
            _client,
            "Evening Reading",
            nowUtc.AddMinutes(-90),
            nowUtc.AddMinutes(-60),
            dailyHabit.Id
        );
        var weeklyBlock = await CreateBlockAsync(
            _client,
            "Strength Training",
            nowUtc.AddMinutes(-90),
            nowUtc.AddMinutes(-45),
            weeklyHabit.Id
        );
        var graceBlock = await CreateBlockAsync(
            _client,
            "Grace Check",
            nowUtc.AddMinutes(-30),
            nowUtc.AddMinutes(-15),
            graceHabit.Id
        );
        var tooOldBlock = await CreateBlockAsync(
            _client,
            "Yesterday Forgotten",
            nowUtc.AddHours(-14),
            nowUtc.AddHours(-13),
            dailyHabit.Id
        );
        var mutedBlock = await CreateBlockAsync(
            _client,
            "Muted Stretch",
            nowUtc.AddMinutes(-75),
            nowUtc.AddMinutes(-60),
            mutedHabit.Id
        );
        var proposedBlock = await CreateBlockAsync(
            _client,
            "Unconfirmed Draft",
            nowUtc.AddMinutes(-90),
            nowUtc.AddMinutes(-60),
            dailyHabit.Id
        );
        var preLoggedBlock = await CreateBlockAsync(
            _client,
            "Pre-logged Breathwork",
            nowUtc.AddMinutes(-75),
            nowUtc.AddMinutes(-60),
            reconciledHabit.Id
        );

        var habitLoggedViaTodayBlock = await CreateBlockAsync(
            _client,
            "Evening Reading Direct Log",
            nowUtc.AddMinutes(-50),
            nowUtc.AddMinutes(-35),
            dailyHabit.Id
        );

        var msBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Read Philosophy: Finish Chapter 1",
                nowUtc.AddHours(2),
                nowUtc.AddHours(2).AddMinutes(30),
                GoalMilestoneId: milestone.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, msBlockResp.StatusCode);
        var msBlock = (await msBlockResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;

        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(
                BlockIds:
                [
                    dailyBlock.Id,
                    weeklyBlock.Id,
                    graceBlock.Id,
                    tooOldBlock.Id,
                    mutedBlock.Id,
                    preLoggedBlock.Id,
                    habitLoggedViaTodayBlock.Id,
                    msBlock.Id,
                ],
                SyncToGoogleCalendar: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmedSchedule = (await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>())!;
        var syncedWeeklyBlock = confirmedSchedule.Blocks.First(b => b.Id == weeklyBlock.Id);
        Assert.IsFalse(string.IsNullOrWhiteSpace(syncedWeeklyBlock.ExternalGoogleEventId));

        // 1. Toggling milestone complete immediately marks its scheduled block Completed
        var toggleMsResp = await _client.PostAsJsonAsync(
            $"/api/goals/milestones/{milestone.Id}/toggle",
            new { }
        );
        Assert.AreEqual(HttpStatusCode.OK, toggleMsResp.StatusCode);
        var afterMsSched = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            ScheduledBlockStatus.Completed,
            afterMsSched.Blocks.First(b => b.Id == msBlock.Id).Status
        );

        using (var seedScope = _factory.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var proposedEntity = await db.ScheduledBlocks.FirstAsync(b =>
                b.UserId == auth.Id && b.Id == proposedBlock.Id
            );
            proposedEntity.Status = ScheduledBlockStatus.Proposed;

            db.HabitLogs.Add(
                new App.Data.Entities.HabitLog
                {
                    Id = Guid.NewGuid(),
                    UserId = auth.Id,
                    HabitId = reconciledHabit.Id,
                    LocalDate = today,
                    Status = HabitLogStatus.Full,
                    CompletedAtUtc = nowUtc.AddMinutes(-50),
                }
            );
            await db.SaveChangesAsync();
        }

        // Keep proposedBlock strictly Proposed
        var beforePassSched = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            ScheduledBlockStatus.Proposed,
            beforePassSched.Blocks.First(b => b.Id == proposedBlock.Id).Status
        );

        var delExtraResp = await _client.DeleteAsync(
            $"/api/schedule/blocks/{habitLoggedViaTodayBlock.Id}"
        );
        Assert.AreEqual(HttpStatusCode.NoContent, delExtraResp.StatusCode);

        // 3. First reminder pass -> sends reminders ONLY for dailyBlock and weeklyBlock; auto-reconciles preLoggedBlock
        using (var scope1 = _factory.Services.CreateScope())
        {
            var sched = scope1.ServiceProvider.GetRequiredService<IScheduleService>();
            var pass1 = await sched.RunOverdueBlockReminderPassAsync(nowUtc);
            Assert.IsGreaterThanOrEqualTo(1, pass1.UsersEvaluated);
            Assert.AreEqual(1, pass1.BlocksAutoReconciled);
            Assert.AreEqual(3, pass1.OverdueBlocksFound); // daily, weekly, muted (muted doesn't send push)
            Assert.AreEqual(2, pass1.RemindersSent);

            // Second pass 5 minutes later deduplicates identically
            var pass2 = await sched.RunOverdueBlockReminderPassAsync(nowUtc.AddMinutes(5));
            Assert.AreEqual(0, pass2.RemindersSent);
        }

        var feed = (await _client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications"))!;
        var dailyNotif = feed.Items.FirstOrDefault(n =>
            n.ActionUrl == $"/schedule?date={today:yyyy-MM-dd}&block={dailyBlock.Id}"
        );
        var weeklyNotif = feed.Items.FirstOrDefault(n =>
            n.ActionUrl == $"/schedule?date={today:yyyy-MM-dd}&block={weeklyBlock.Id}"
        );
        Assert.IsNotNull(dailyNotif);
        Assert.IsNotNull(weeklyNotif);
        StringAssert.Contains(dailyNotif.Body, "later today");
        StringAssert.Contains(weeklyNotif.Body, "later this week");
        Assert.IsNull(
            feed.Items.FirstOrDefault(n =>
                n.Title.Contains("Muted Stretch", StringComparison.Ordinal)
            )
        );

        // Verify auto-reconciled block is now Completed
        var postPassSched = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            ScheduledBlockStatus.Completed,
            postPassSched.Blocks.First(b => b.Id == preLoggedBlock.Id).Status
        );

        // 4. Smart reschedule weeklyBlock for LaterThisWeek -> lands on future day in preferred window & updates Google Calendar
        _factory.FakeGoogleClient.UpsertedEvents.Clear();
        var rescheduleResp = await _client.PostAsJsonAsync(
            $"/api/schedule/blocks/{weeklyBlock.Id}/reschedule",
            new RescheduleBlockRequest(Scope: RescheduleBlockScope.LaterThisWeek)
        );
        Assert.AreEqual(HttpStatusCode.OK, rescheduleResp.StatusCode);
        var rescheduledWeekly = (
            await rescheduleResp.Content.ReadFromJsonAsync<ScheduledBlockDto>()
        )!;
        Assert.AreEqual(today.AddDays(1), rescheduledWeekly.LocalDate);
        Assert.AreEqual(18, rescheduledWeekly.StartUtc.Hour);
        Assert.AreEqual(ScheduledBlockStatus.Synced, rescheduledWeekly.Status);
        Assert.AreEqual(HabitCadenceType.TimesPerWeek, rescheduledWeekly.HabitCadenceType);
        Assert.IsTrue(
            _factory.FakeGoogleClient.UpsertedEvents.Any(u =>
                u.Input.ExistingEventId == syncedWeeklyBlock.ExternalGoogleEventId
                && u.Input.StartUtc == rescheduledWeekly.StartUtc
            )
        );

        // Missing the NEWLY rescheduled EndUtc generates a fresh reminder
        using (var scope2 = _factory.Services.CreateScope())
        {
            var sched = scope2.ServiceProvider.GetRequiredService<IScheduleService>();
            var pass3 = await sched.RunOverdueBlockReminderPassAsync(
                rescheduledWeekly.EndUtc.AddMinutes(35)
            );
            Assert.IsGreaterThanOrEqualTo(1, pass3.RemindersSent);
        }

        // 5. Complete dailyBlock via schedule complete endpoint -> marks block Completed and logs HabitLog Full
        var completeResp = await _client.PostAsJsonAsync(
            $"/api/schedule/blocks/{dailyBlock.Id}/complete",
            new CompleteScheduledBlockRequest(AsMinimumViable: false)
        );
        Assert.AreEqual(HttpStatusCode.OK, completeResp.StatusCode);
        var completedDaily = (await completeResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;
        Assert.AreEqual(ScheduledBlockStatus.Completed, completedDaily.Status);

        var updatedDailyHabit = (
            await _client.GetFromJsonAsync<HabitDto>($"/api/habits/{dailyHabit.Id}")
        )!;
        Assert.AreEqual(HabitLogStatus.Full, updatedDailyHabit.Adherence.TodayLog?.Status);

        // 6. Logging a habit directly on Today immediately marks any remaining active block for that habit+date Completed
        var activeCheckBlock = await CreateBlockAsync(
            _client,
            "Evening Reading Check",
            nowUtc.AddHours(6),
            nowUtc.AddHours(6).AddMinutes(30),
            graceHabit.Id
        );
        var graceLogResp = await _client.PostAsJsonAsync(
            $"/api/habits/{graceHabit.Id}/logs",
            new RecordHabitLogRequest(LocalDate: today, Status: HabitLogStatus.Full)
        );
        Assert.AreEqual(HttpStatusCode.OK, graceLogResp.StatusCode);

        var afterGraceLogSched = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            ScheduledBlockStatus.Completed,
            afterGraceLogSched.Blocks.First(b => b.Id == activeCheckBlock.Id).Status
        );
    }

    [TestMethod]
    public async Task TwoWayGoogleSync_PullsMovedAndResizedBlocks_HandlesOutOfWindowMoves_AndSkipsDeletedEvents()
    {
        var auth = await RegisterAndAuthorizeAsync(_client, "twoway@example.com", "twowayuser");

        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        Assert.AreEqual(HttpStatusCode.OK, startResp.StatusCode);
        var startDto = await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto!.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var cbResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=twoway-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, cbResp.StatusCode);

        var prefsResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "America/Denver",
                ActiveDayStartLocal: "07:00",
                ActiveDayEndLocal: "22:00"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);

        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Climb Session", EstimatedMinutes: 60)
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var today = await GetUserTodayAsync(_client);
        var day1 = today.AddDays(1);
        var baseStart = new DateTimeOffset(
            day1.Year,
            day1.Month,
            day1.Day,
            16,
            0,
            0,
            TimeSpan.Zero
        ); // 9:00 AM Denver

        // Create 5 blocks:
        // 1) movedToConflictBlock: moved + resized onto a primary calendar meeting -> triggers conflict, then moved to free slot -> clears conflict
        // 2) movedAndStaleTitleBlock: moved in Google AND still has stale title in Google -> keeps new time AND pushes Coach title with new time
        // 3) movedOutOfWindowBlock: dragged to +21 days out (omitted from 15-day ListEventsAsync, returned by GetCoachEventAsync)
        // 4) deletedInGoogleBlock: deleted in Google (missing from list + GetCoachEventAsync returns null -> Skipped & unlinked)
        // 5) completedBlock: already Completed -> untouched even if moved/deleted in Google
        var movedToConflictBlock = await CreateBlockAsync(
            _client,
            "Climb Session",
            baseStart,
            baseStart.AddHours(1),
            habit.Id
        );
        var movedAndStaleTitleBlock = await CreateBlockAsync(
            _client,
            "Old Block Name",
            baseStart.AddHours(2),
            baseStart.AddHours(3),
            habit.Id
        );
        var movedOutOfWindowBlock = await CreateBlockAsync(
            _client,
            "Future Climb",
            baseStart.AddHours(4),
            baseStart.AddHours(5),
            habit.Id
        );
        var deletedInGoogleBlock = await CreateBlockAsync(
            _client,
            "Cancelled Climb",
            baseStart.AddHours(6),
            baseStart.AddHours(7),
            habit.Id
        );
        var completedBlock = await CreateBlockAsync(
            _client,
            "Done Earlier",
            baseStart.AddHours(8),
            baseStart.AddHours(9),
            habit.Id
        );

        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(
                BlockIds:
                [
                    movedToConflictBlock.Id,
                    movedAndStaleTitleBlock.Id,
                    movedOutOfWindowBlock.Id,
                    deletedInGoogleBlock.Id,
                    completedBlock.Id,
                ],
                SyncToGoogleCalendar: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);

        var confirmedSched = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={day1:yyyy-MM-dd}&days=1"
            )
        )!;

        var ev1Id = confirmedSched
            .Blocks.First(b => b.Id == movedToConflictBlock.Id)
            .ExternalGoogleEventId!;
        var ev2Id = confirmedSched
            .Blocks.First(b => b.Id == movedAndStaleTitleBlock.Id)
            .ExternalGoogleEventId!;
        var ev3Id = confirmedSched
            .Blocks.First(b => b.Id == movedOutOfWindowBlock.Id)
            .ExternalGoogleEventId!;
        var ev4Id = confirmedSched
            .Blocks.First(b => b.Id == deletedInGoogleBlock.Id)
            .ExternalGoogleEventId!;
        var ev5Id = confirmedSched
            .Blocks.First(b => b.Id == completedBlock.Id)
            .ExternalGoogleEventId!;

        // Rename block 2 directly in DB without pushing to Google so Google still holds stale summary
        // and mark block 5 Completed in DB
        using (var dbScope = _factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var b2 = await db.ScheduledBlocks.FirstAsync(b =>
                b.UserId == auth.Id && b.Id == movedAndStaleTitleBlock.Id
            );
            b2.Title = "Renamed In Coach";

            var b5 = await db.ScheduledBlocks.FirstAsync(b =>
                b.UserId == auth.Id && b.Id == completedBlock.Id
            );
            b5.Status = ScheduledBlockStatus.Completed;
            await db.SaveChangesAsync();
        }

        // Primary calendar has meeting at day2 17:00-18:00Z
        var day2 = day1.AddDays(1);
        var primaryBusyStart = new DateTimeOffset(
            day2.Year,
            day2.Month,
            day2.Day,
            17,
            0,
            0,
            TimeSpan.Zero
        );
        var primaryBusyEnd = primaryBusyStart.AddHours(1);
        _factory.FakeGoogleClient.EventsByCalendarId["primary"] =
        [
            new GoogleExternalEventItem(
                "primary-busy-1",
                "primary",
                "Client Meeting",
                primaryBusyStart,
                primaryBusyEnd,
                false,
                ExternalEventBusyState.Busy
            ),
        ];

        // 1) Simulate moves/resizes + out-of-window move + deletion in Google Calendar
        var moved1Start = primaryBusyStart.AddMinutes(15); // overlaps Client Meeting!
        var moved1End = moved1Start.AddMinutes(90); // resized from 60m -> 90m
        var moved2Start = baseStart.AddDays(2).AddHours(1);
        var moved2End = moved2Start.AddMinutes(45);
        var outOfWindowStart = new DateTimeOffset(
            today.AddDays(21).Year,
            today.AddDays(21).Month,
            today.AddDays(21).Day,
            19,
            0,
            0,
            TimeSpan.Zero
        );
        var outOfWindowEnd = outOfWindowStart.AddMinutes(75);
        var movedCompletedStart = baseStart.AddDays(3);
        var movedCompletedEnd = movedCompletedStart.AddHours(1);

        _factory.FakeGoogleClient.EventsByCalendarId["coach-sub-cal-123"] =
        [
            new GoogleExternalEventItem(
                ev1Id,
                "coach-sub-cal-123",
                "Climb Session",
                moved1Start,
                moved1End,
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                ev2Id,
                "coach-sub-cal-123",
                "Old Block Name",
                moved2Start,
                moved2End,
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                ev5Id,
                "coach-sub-cal-123",
                "Done Earlier",
                movedCompletedStart,
                movedCompletedEnd,
                false,
                ExternalEventBusyState.Busy
            ),
        ];

        // Ev3 is outside 15-day list window -> omitted from ListEventsAsync, returned by GetCoachEventAsync
        _factory.FakeGoogleClient.CoachEventsById[ev3Id] = new GoogleExternalEventItem(
            ev3Id,
            "coach-sub-cal-123",
            "Future Climb",
            outOfWindowStart,
            outOfWindowEnd,
            false,
            ExternalEventBusyState.Busy
        );
        // Ev4 deleted in Google -> omitted from ListEventsAsync and GetCoachEventAsync returns null
        _factory.FakeGoogleClient.DeletedCoachEventIds.Add(ev4Id);

        _factory.FakeGoogleClient.UpsertedEvents.Clear();

        var sync1Resp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, sync1Resp.StatusCode);
        var sync1 = (await sync1Resp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;

        Assert.AreEqual(3, sync1.BlocksUpdatedFromGoogle);
        Assert.AreEqual(1, sync1.BlocksRemovedFromGoogle);
        Assert.IsGreaterThanOrEqualTo(1, sync1.ConflictsDetected);

        // Verify block states in DB directly for full date range (including +21d)
        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var blocks = await db
                .ScheduledBlocks.AsNoTracking()
                .Where(b => b.UserId == auth.Id)
                .ToListAsync();

            var updated1 = blocks.First(b => b.Id == movedToConflictBlock.Id);
            Assert.AreEqual(moved1Start, updated1.StartUtc);
            Assert.AreEqual(moved1End, updated1.EndUtc);
            Assert.AreEqual(day2, updated1.LocalDate);
            Assert.IsTrue(updated1.HasConflict);
            Assert.AreEqual(ScheduledBlockStatus.ConflictDetected, updated1.Status);

            var updated2 = blocks.First(b => b.Id == movedAndStaleTitleBlock.Id);
            Assert.AreEqual("Renamed In Coach", updated2.Title);
            Assert.AreEqual(moved2Start, updated2.StartUtc);
            Assert.AreEqual(moved2End, updated2.EndUtc);

            // Title push for block 2 must preserve moved2Start/moved2End!
            Assert.IsTrue(
                _factory.FakeGoogleClient.UpsertedEvents.Any(u =>
                    u.Input.ExistingEventId == ev2Id
                    && u.Input.Summary == "Renamed In Coach"
                    && u.Input.StartUtc == moved2Start
                    && u.Input.EndUtc == moved2End
                )
            );

            var updated3 = blocks.First(b => b.Id == movedOutOfWindowBlock.Id);
            Assert.AreEqual(today.AddDays(21), updated3.LocalDate);
            Assert.AreEqual(outOfWindowStart, updated3.StartUtc);
            Assert.AreEqual(outOfWindowEnd, updated3.EndUtc);
            Assert.AreEqual(ev3Id, updated3.ExternalGoogleEventId);
            Assert.AreEqual(ScheduledBlockStatus.Synced, updated3.Status);

            var removed4 = blocks.First(b => b.Id == deletedInGoogleBlock.Id);
            Assert.IsNull(removed4.ExternalGoogleEventId);
            Assert.AreEqual(ScheduledBlockStatus.Skipped, removed4.Status);
            Assert.IsFalse(removed4.HasConflict);

            // Ev4 must NOT have been recreated when deleted in Google
            Assert.IsFalse(
                _factory.FakeGoogleClient.UpsertedEvents.Any(u =>
                    u.Input.Summary == "Cancelled Climb"
                )
            );

            var untouched5 = blocks.First(b => b.Id == completedBlock.Id);
            Assert.AreEqual(ScheduledBlockStatus.Completed, untouched5.Status);
            Assert.AreEqual(baseStart.AddHours(8), untouched5.StartUtc);
        }

        // 2) Now drag block 1 off the conflict to a free slot in Google -> conflict clears cleanly
        var freeStart = primaryBusyEnd.AddHours(1);
        var freeEnd = freeStart.AddMinutes(90);
        _factory.FakeGoogleClient.EventsByCalendarId["coach-sub-cal-123"] =
        [
            new GoogleExternalEventItem(
                ev1Id,
                "coach-sub-cal-123",
                "Climb Session",
                freeStart,
                freeEnd,
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                ev2Id,
                "coach-sub-cal-123",
                "Renamed In Coach",
                moved2Start,
                moved2End,
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                ev5Id,
                "coach-sub-cal-123",
                "Done Earlier",
                movedCompletedStart,
                movedCompletedEnd,
                false,
                ExternalEventBusyState.Busy
            ),
        ];

        var sync2Resp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, sync2Resp.StatusCode);
        var sync2 = (await sync2Resp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;

        Assert.AreEqual(1, sync2.BlocksUpdatedFromGoogle);
        Assert.AreEqual(0, sync2.BlocksRemovedFromGoogle);
        Assert.AreEqual(0, sync2.ConflictsDetected);

        var schedDay2 = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={day2:yyyy-MM-dd}&days=1"
            )
        )!;
        var clearedBlock1 = schedDay2.Blocks.First(b => b.Id == movedToConflictBlock.Id);
        Assert.AreEqual(freeStart, clearedBlock1.StartUtc);
        Assert.AreEqual(freeEnd, clearedBlock1.EndUtc);
        Assert.IsFalse(clearedBlock1.HasConflict);
        Assert.AreEqual(ScheduledBlockStatus.Synced, clearedBlock1.Status);
    }

    [TestMethod]
    public async Task CalendarReminders_InheritOverrideAggregateResyncAndValidate()
    {
        var auth = await RegisterAndAuthorizeAsync(
            _client,
            "reminders@coach.test",
            "remindersuser"
        );

        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        Assert.AreEqual(HttpStatusCode.OK, startResp.StatusCode);
        var startDto = await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto!.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var cbResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=rem-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, cbResp.StatusCode);

        // Validation: Custom requires 0..40320 minutes
        var invalidGoalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(
                Title: "Invalid Goal",
                CalendarReminderMode: CalendarReminderMode.Custom,
                CalendarReminderMinutes: null
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, invalidGoalResp.StatusCode);

        var invalidHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Invalid Habit",
                CalendarReminderMode: CalendarReminderMode.Custom,
                CalendarReminderMinutes: -1
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, invalidHabitResp.StatusCode);

        // Create Goal with Custom 20m reminder
        var goalResp = await _client.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest(
                Title: "Run 10K",
                CalendarReminderMode: CalendarReminderMode.Custom,
                CalendarReminderMinutes: 20
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, goalResp.StatusCode);
        var goal = (await goalResp.Content.ReadFromJsonAsync<GoalDto>())!;
        Assert.AreEqual(CalendarReminderMode.Custom, goal.CalendarReminderMode);
        Assert.AreEqual(20, goal.CalendarReminderMinutes);

        var msResp = await _client.PostAsJsonAsync(
            $"/api/goals/{goal.Id}/milestones",
            new UpsertGoalMilestoneRequest(Title: "Register for race", EstimatedMinutes: 15)
        );
        Assert.AreEqual(HttpStatusCode.Created, msResp.StatusCode);
        var milestone = (await msResp.Content.ReadFromJsonAsync<GoalMilestoneDto>())!;

        // Inheriting habit linked to Goal
        var inheritHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Easy Run", GoalId: goal.Id, EstimatedMinutes: 30)
        );
        Assert.AreEqual(HttpStatusCode.Created, inheritHabitResp.StatusCode);
        var inheritHabit = (await inheritHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        // Overriding habit linked to Goal (Custom 5m)
        var overrideHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Mobility Drill",
                GoalId: goal.Id,
                EstimatedMinutes: 15,
                CalendarReminderMode: CalendarReminderMode.Custom,
                CalendarReminderMinutes: 5
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, overrideHabitResp.StatusCode);
        var overrideHabit = (await overrideHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        // Linked habit explicitly disabled (None)
        var noneHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Foam Roll",
                GoalId: goal.Id,
                EstimatedMinutes: 10,
                CalendarReminderMode: CalendarReminderMode.None
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, noneHabitResp.StatusCode);
        var noneHabit = (await noneHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        // Standalone habit with Custom 0m (at start)
        var atStartHabitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(
                Title: "Evening Journal",
                EstimatedMinutes: 15,
                CalendarReminderMode: CalendarReminderMode.Custom,
                CalendarReminderMinutes: 0
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, atStartHabitResp.StatusCode);
        var atStartHabit = (await atStartHabitResp.Content.ReadFromJsonAsync<HabitDto>())!;
        Assert.AreEqual(0, atStartHabit.CalendarReminderMinutes);

        // RoutineStack containing inheriting habit (20m) and override habit (5m) -> picks 20m
        var routineResp = await _client.PostAsJsonAsync(
            "/api/routines",
            new UpsertRoutineStackRequest(
                Name: "Training Warmup",
                OrderedHabitIds: [inheritHabit.Id, overrideHabit.Id]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, routineResp.StatusCode);
        var routine = (await routineResp.Content.ReadFromJsonAsync<RoutineStackDto>())!;

        var today = await GetUserTodayAsync(_client);
        var dayStart = new DateTimeOffset(
            today.Year,
            today.Month,
            today.Day,
            9,
            0,
            0,
            TimeSpan.Zero
        );

        var msBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Run 10K: Register for race",
                dayStart,
                dayStart.AddMinutes(15),
                GoalMilestoneId: milestone.Id
            )
        );
        var msBlock = (await msBlockResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;
        var inheritBlock = await CreateBlockAsync(
            _client,
            "Easy Run",
            dayStart.AddHours(1),
            dayStart.AddHours(1).AddMinutes(30),
            inheritHabit.Id
        );
        var overrideBlock = await CreateBlockAsync(
            _client,
            "Mobility Drill",
            dayStart.AddHours(2),
            dayStart.AddHours(2).AddMinutes(15),
            overrideHabit.Id
        );
        var noneBlock = await CreateBlockAsync(
            _client,
            "Foam Roll",
            dayStart.AddHours(3),
            dayStart.AddHours(3).AddMinutes(10),
            noneHabit.Id
        );
        var atStartBlock = await CreateBlockAsync(
            _client,
            "Evening Journal",
            dayStart.AddHours(4),
            dayStart.AddHours(4).AddMinutes(15),
            atStartHabit.Id
        );
        var routineBlockResp = await _client.PostAsJsonAsync(
            "/api/schedule/blocks",
            new CreateOrUpdateBlockRequest(
                "Training Warmup",
                dayStart.AddHours(5),
                dayStart.AddHours(5).AddMinutes(45),
                RoutineStackId: routine.Id
            )
        );
        var routineBlock = (await routineBlockResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;

        // Completed inheriting block should NOT be re-synced on Goal reminder edit
        var completedInheritBlock = await CreateBlockAsync(
            _client,
            "Easy Run Done",
            dayStart.AddHours(6),
            dayStart.AddHours(6).AddMinutes(30),
            inheritHabit.Id
        );

        _factory.FakeGoogleClient.UpsertedEvents.Clear();
        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(
                BlockIds:
                [
                    msBlock.Id,
                    inheritBlock.Id,
                    overrideBlock.Id,
                    noneBlock.Id,
                    atStartBlock.Id,
                    routineBlock.Id,
                    completedInheritBlock.Id,
                ],
                SyncToGoogleCalendar: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmedSchedule = (await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>())!;

        var msEvent = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.Summary == "Run 10K: Register for race"
        );
        Assert.AreEqual(GoogleCalendarEventReminder.Popup(20), msEvent.Input.Reminder);

        var inheritEvent = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.Summary == "Easy Run"
        );
        Assert.AreEqual(GoogleCalendarEventReminder.Popup(20), inheritEvent.Input.Reminder);

        var overrideEvent = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.Summary == "Mobility Drill"
        );
        Assert.AreEqual(GoogleCalendarEventReminder.Popup(5), overrideEvent.Input.Reminder);

        var noneEvent = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.Summary == "Foam Roll"
        );
        Assert.AreEqual(GoogleCalendarEventReminder.Disabled, noneEvent.Input.Reminder);

        var atStartEvent = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.Summary == "Evening Journal"
        );
        Assert.AreEqual(GoogleCalendarEventReminder.Popup(0), atStartEvent.Input.Reminder);

        var routineEvent = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.Summary == "Training Warmup"
        );
        Assert.AreEqual(GoogleCalendarEventReminder.Popup(20), routineEvent.Input.Reminder);

        var completedEventId = confirmedSchedule
            .Blocks.Single(b => b.Id == completedInheritBlock.Id)
            .ExternalGoogleEventId!;
        var overrideEventId = confirmedSchedule
            .Blocks.Single(b => b.Id == overrideBlock.Id)
            .ExternalGoogleEventId!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.ScheduledBlocks.FirstAsync(b =>
                b.UserId == auth.Id && b.Id == completedInheritBlock.Id
            );
            entity.Status = ScheduledBlockStatus.Completed;
            await db.SaveChangesAsync();
        }

        // Update Goal reminder from 20 -> 45: re-syncs milestone, inheriting habit, and routine; skips overridden & completed
        _factory.FakeGoogleClient.UpsertedEvents.Clear();
        var updateGoalResp = await _client.PutAsJsonAsync(
            $"/api/goals/{goal.Id}",
            new UpsertGoalRequest(
                Title: "Run 10K",
                CalendarReminderMode: CalendarReminderMode.Custom,
                CalendarReminderMinutes: 45
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateGoalResp.StatusCode);

        var goalResyncs = _factory.FakeGoogleClient.UpsertedEvents.ToList();
        Assert.IsTrue(
            goalResyncs.Any(e =>
                e.Input.Summary == "Run 10K: Register for race"
                && e.Input.Reminder == GoogleCalendarEventReminder.Popup(45)
            )
        );
        Assert.IsTrue(
            goalResyncs.Any(e =>
                e.Input.Summary == "Easy Run"
                && e.Input.Reminder == GoogleCalendarEventReminder.Popup(45)
            )
        );
        Assert.IsTrue(
            goalResyncs.Any(e =>
                e.Input.Summary == "Training Warmup"
                && e.Input.Reminder == GoogleCalendarEventReminder.Popup(45)
            )
        );
        Assert.IsFalse(goalResyncs.Any(e => e.Input.ExistingEventId == overrideEventId));
        Assert.IsFalse(goalResyncs.Any(e => e.Input.ExistingEventId == completedEventId));

        // Update overriding habit from Custom(5) -> None (and verify stale minutes cleared)
        _factory.FakeGoogleClient.UpsertedEvents.Clear();
        var updateOverrideResp = await _client.PutAsJsonAsync(
            $"/api/habits/{overrideHabit.Id}",
            new UpsertHabitRequest(
                Title: "Mobility Drill",
                GoalId: goal.Id,
                EstimatedMinutes: 15,
                CalendarReminderMode: CalendarReminderMode.None,
                CalendarReminderMinutes: 5
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateOverrideResp.StatusCode);
        var updatedOverride = (await updateOverrideResp.Content.ReadFromJsonAsync<HabitDto>())!;
        Assert.AreEqual(CalendarReminderMode.None, updatedOverride.CalendarReminderMode);
        Assert.IsNull(updatedOverride.CalendarReminderMinutes);

        var habitResync = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.ExistingEventId == overrideEventId
        );
        Assert.AreEqual(GoogleCalendarEventReminder.Disabled, habitResync.Input.Reminder);

        // Title repair during /api/calendar/sync preserves reminder
        _factory.FakeGoogleClient.UpsertedEvents.Clear();
        var msEventId = confirmedSchedule
            .Blocks.Single(b => b.Id == msBlock.Id)
            .ExternalGoogleEventId!;
        _factory.FakeGoogleClient.EventsByCalendarId["coach-sub-cal-123"] =
        [
            new GoogleExternalEventItem(
                msEventId,
                "coach-sub-cal-123",
                "Stale Milestone Title",
                dayStart,
                dayStart.AddMinutes(15),
                false,
                ExternalEventBusyState.Busy
            ),
        ];
        var syncResp = await _client.PostAsync("/api/calendar/sync", null);
        Assert.AreEqual(HttpStatusCode.OK, syncResp.StatusCode);
        var repairUpsert = _factory.FakeGoogleClient.UpsertedEvents.Single(e =>
            e.Input.ExistingEventId == msEventId
        );
        Assert.AreEqual("Run 10K: Register for race", repairUpsert.Input.Summary);
        Assert.AreEqual(GoogleCalendarEventReminder.Popup(45), repairUpsert.Input.Reminder);
    }

    [TestMethod]
    public async Task IgnoreConflict_PersistsAcrossResync_CatchesNewOverlaps_SupportsRestore_AndWorksOverMcp()
    {
        var auth = await RegisterAndAuthorizeAsync(_client, "ignoreconf@example.com", "ignoreuser");

        var createIcsResp = await _client.PostAsJsonAsync(
            "/api/calendar/ics",
            new CreateIcsSubscriptionRequest(
                "Personal Feed",
                "https://calendar.example.com/private/personal.ics"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createIcsResp.StatusCode);

        var today = await GetUserTodayAsync(_client);
        var eventStart = new DateTimeOffset(
            today.AddDays(1).Year,
            today.AddDays(1).Month,
            today.AddDays(1).Day,
            14,
            0,
            0,
            TimeSpan.Zero
        );
        var eventEnd = eventStart.AddHours(1);

        _factory.FakeIcsClient.NextIcsPayload = $"""
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:personal-errand-1
            SUMMARY:Existing Personal Errand
            DTSTART:{eventStart:yyyyMMddTHHmmssZ}
            DTEND:{eventEnd:yyyyMMddTHHmmssZ}
            END:VEVENT
            END:VCALENDAR
            """;

        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Afternoon Reading", EstimatedMinutes: 30)
        );
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var block = await CreateBlockAsync(
            _client,
            "Afternoon Reading",
            eventStart.AddMinutes(10),
            eventStart.AddMinutes(40),
            habit.Id
        );

        var sync1Resp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, sync1Resp.StatusCode);
        var sync1 = (await sync1Resp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;
        Assert.AreEqual(1, sync1.ConflictsDetected);

        // Ignore the conflict on this block
        var ignoreResp = await _client.PostAsJsonAsync(
            $"/api/schedule/conflicts/{block.Id}/resolve",
            new ResolveConflictRequest(ConflictResolutionAction.IgnoreConflict)
        );
        Assert.AreEqual(HttpStatusCode.OK, ignoreResp.StatusCode);
        var ignoredBlock = (await ignoreResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;
        Assert.IsFalse(ignoredBlock.HasConflict);
        Assert.IsTrue(ignoredBlock.HasIgnoredConflicts);
        Assert.AreEqual(ScheduledBlockStatus.Confirmed, ignoredBlock.Status);
        Assert.IsNull(ignoredBlock.ConflictReason);

        var conflictsAfterIgnore = await _client.GetFromJsonAsync<List<ScheduledBlockDto>>(
            "/api/schedule/conflicts"
        );
        Assert.IsNotNull(conflictsAfterIgnore);
        Assert.IsEmpty(conflictsAfterIgnore);

        // Re-sync with the SAME overlapping event -> stays ignored
        var sync2Resp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, sync2Resp.StatusCode);
        var sync2 = (await sync2Resp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;
        Assert.AreEqual(0, sync2.ConflictsDetected);

        var scheduleAfterSync2 = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today.AddDays(1):yyyy-MM-dd}&days=1"
            )
        )!;
        var blockAfterSync2 = scheduleAfterSync2.Blocks.Single(b => b.Id == block.Id);
        Assert.IsFalse(blockAfterSync2.HasConflict);
        Assert.IsTrue(blockAfterSync2.HasIgnoredConflicts);

        // Adding a NEW overlapping event flags a new conflict despite event 1 being ignored
        _factory.FakeIcsClient.NextIcsPayload = $"""
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:personal-errand-1
            SUMMARY:Existing Personal Errand
            DTSTART:{eventStart:yyyyMMddTHHmmssZ}
            DTEND:{eventEnd:yyyyMMddTHHmmssZ}
            END:VEVENT
            BEGIN:VEVENT
            UID:surprise-dentist-2
            SUMMARY:Surprise Dentist Visit
            DTSTART:{eventStart:yyyyMMddTHHmmssZ}
            DTEND:{eventEnd:yyyyMMddTHHmmssZ}
            END:VEVENT
            END:VCALENDAR
            """;

        var sync3Resp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, sync3Resp.StatusCode);
        var sync3 = (await sync3Resp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;
        Assert.AreEqual(1, sync3.ConflictsDetected);

        var conflictsAfterNew = await _client.GetFromJsonAsync<List<ScheduledBlockDto>>(
            "/api/schedule/conflicts"
        );
        Assert.HasCount(1, conflictsAfterNew!);
        StringAssert.Contains(conflictsAfterNew![0].ConflictReason!, "Surprise Dentist Visit");

        // Resolve via MCP tool using IgnoreConflict
        var patResp = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Ignore Conflict MCP")
        );
        var pat = (await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>())!;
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
        var mcpResolve = await mcpClient.CallToolAsync(
            "resolve_schedule_conflict",
            new Dictionary<string, object?>
            {
                ["blockId"] = block.Id.ToString(),
                ["action"] = nameof(ConflictResolutionAction.IgnoreConflict),
            }
        );
        Assert.AreNotEqual(true, mcpResolve.IsError);
        StringAssert.Contains(
            ((TextContentBlock)mcpResolve.Content[0]).Text,
            "\"hasConflict\":false"
        );

        // Cross-user restore check -> 403 Forbidden
        using var otherClient = _factory.CreateClient();
        await RegisterAndAuthorizeAsync(otherClient, "otherrestore@example.com", "otherrestore");
        var forbiddenRestore = await otherClient.PostAsync(
            $"/api/schedule/conflicts/{block.Id}/restore",
            null
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, forbiddenRestore.StatusCode);

        // Owner restore clears ignored list and restores conflict detection
        var restoreResp = await _client.PostAsync(
            $"/api/schedule/conflicts/{block.Id}/restore",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, restoreResp.StatusCode);
        var restored = (await restoreResp.Content.ReadFromJsonAsync<ScheduledBlockDto>())!;
        Assert.IsFalse(restored.HasIgnoredConflicts);
        Assert.IsTrue(restored.HasConflict);
        Assert.AreEqual(ScheduledBlockStatus.ConflictDetected, restored.Status);
    }

    [TestMethod]
    public async Task GoogleAllDayEvents_AnchorToUserLocalTimeZone_AndDoNotBleedIntoPreviousDay()
    {
        await RegisterAndAuthorizeAsync(_client, "alldaytz@example.com", "alldaytzuser");

        var prefsResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(TimeZoneId: "America/Denver")
        );
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);

        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        var startDto = (await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>())!;
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var cbResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=mock-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, cbResp.StatusCode);

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var today = await GetUserTodayAsync(_client);
        var tomorrow = today.AddDays(1);
        var endExclusive = tomorrow.AddDays(7);

        // Schedule an evening habit block today (7:00 PM - 7:30 PM local)
        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Evening Review", EstimatedMinutes: 30)
        );
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;
        await CreateBlockAsync(
            _client,
            "Evening Review",
            DeterministicScheduler.LocalToUtc(today, new TimeOnly(19, 0), denverTz),
            DeterministicScheduler.LocalToUtc(today, new TimeOnly(19, 30), denverTz),
            habit.Id
        );

        // Configure tomorrow-through-next-week all-day event anchored to user's America/Denver midnight
        _factory.FakeGoogleClient.EventsByCalendarId["primary"] =
        [
            new GoogleExternalEventItem(
                "google-allday-trip",
                "primary",
                "Winter Break Trip",
                DeterministicScheduler.LocalToUtc(tomorrow, TimeOnly.MinValue, denverTz),
                DeterministicScheduler.LocalToUtc(endExclusive, TimeOnly.MinValue, denverTz),
                IsAllDay: true,
                ExternalEventBusyState.Busy
            ),
        ];

        var syncResp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, syncResp.StatusCode);
        var syncResult = (await syncResp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;

        Assert.AreEqual(denverTz.Id, _factory.FakeGoogleClient.LastListEventsTimeZone?.Id);
        Assert.AreEqual(0, syncResult.ConflictsDetected);

        var todaySchedule = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.IsEmpty(todaySchedule.ExternalEvents);
        Assert.AreEqual(0, todaySchedule.ConflictCount);

        var weekFromTomorrow = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={tomorrow:yyyy-MM-dd}&days=7"
            )
        )!;
        Assert.HasCount(1, weekFromTomorrow.ExternalEvents);
        Assert.AreEqual("Winter Break Trip", weekFromTomorrow.ExternalEvents[0].Title);
        Assert.IsTrue(weekFromTomorrow.ExternalEvents[0].IsAllDay);

        var dayAfterEnd = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={endExclusive:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.IsEmpty(dayAfterEnd.ExternalEvents);
    }

    [TestMethod]
    public async Task ProposeSchedule_SingleBlockRoutineIncludesAllNonUnscheduledMembers_AndEmptyHintWorks()
    {
        await RegisterAndAuthorizeAsync(_client, "routineblock@example.com", "routineblockuser");

        // Empty user with 0 schedulable habits -> receives actionable EmptyProposalHint
        var emptyPropose = await _client.PostAsJsonAsync(
            "/api/schedule/propose",
            new ProposeScheduleRequest(Days: 1)
        );
        Assert.AreEqual(HttpStatusCode.OK, emptyPropose.StatusCode);
        var emptyDto = (await emptyPropose.Content.ReadFromJsonAsync<DayScheduleDto>())!;
        Assert.IsEmpty(emptyDto.Blocks);
        Assert.IsFalse(string.IsNullOrWhiteSpace(emptyDto.EmptyProposalHint));

        // Create a single-block Routine Stack with two 20-min members where AutoScheduleEnabled is false on members
        var stackResp = await _client.PostAsJsonAsync(
            "/api/routines",
            new UpsertRoutineStackRequest(
                Name: "Morning Kickoff",
                PreferredWindowStartLocal: "08:00",
                PreferredWindowEndLocal: "11:00",
                ScheduleAsSingleBlock: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, stackResp.StatusCode);
        var stack = (await stackResp.Content.ReadFromJsonAsync<RoutineStackDto>())!;

        foreach (var title in new[] { "Hydrate", "Stretch" })
        {
            var hResp = await _client.PostAsJsonAsync(
                "/api/habits",
                new UpsertHabitRequest(
                    Title: title,
                    RoutineStackId: stack.Id,
                    EstimatedMinutes: 20,
                    AutoScheduleEnabled: false
                )
            );
            Assert.AreEqual(HttpStatusCode.Created, hResp.StatusCode);
        }

        var proposedResp = await _client.PostAsJsonAsync(
            "/api/schedule/propose",
            new ProposeScheduleRequest(Days: 1, ReplaceExistingProposals: true)
        );
        Assert.AreEqual(HttpStatusCode.OK, proposedResp.StatusCode);
        var proposed = (await proposedResp.Content.ReadFromJsonAsync<DayScheduleDto>())!;

        var routineBlock = proposed.Blocks.FirstOrDefault(b => b.RoutineStackId == stack.Id);
        Assert.IsNotNull(routineBlock, "Expected single-block routine proposal.");
        Assert.AreEqual(40, routineBlock.DurationMinutes);
    }

    [TestMethod]
    public async Task CreateVacationPass_RemovesScheduledBlocksAndGoogleEvents_AndSuppressesProposalsAndOverdueReminders()
    {
        var auth = await RegisterAndAuthorizeAsync(_client, "vacpass@example.com", "vacpassuser");

        // Connect mock Google Calendar so synced block deletion is verified
        var startOAuth = await (
            await _client.PostAsJsonAsync("/api/calendar/google/start", new { })
        ).Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startOAuth!.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var callbackResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=vac-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, callbackResp.StatusCode);
        StringAssert.Contains(
            callbackResp.Headers.Location?.ToString() ?? "",
            "connected=true",
            $"Callback failed: {callbackResp.Headers.Location}"
        );
        var calStatus = await _client.GetFromJsonAsync<CalendarConnectionDto>(
            "/api/calendar/status"
        );
        Assert.IsTrue(
            calStatus?.IsConnected,
            $"Google not connected. LastError={calStatus?.LastError}"
        );

        var prefsResp = await _client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "America/Denver",
                ActiveDayStartLocal: "06:00",
                ActiveDayEndLocal: "22:30",
                QuietHoursStartLocal: "22:30",
                QuietHoursEndLocal: "06:00",
                EnableOverdueBlockReminders: true,
                OverdueBlockGraceMinutes: 15
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, prefsResp.StatusCode);

        var today = await GetUserTodayAsync(_client);
        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");

        var workHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        Title: "Work Inbox Zero",
                        CadenceType: HabitCadenceType.Daily,
                        StartDate: today,
                        AutoScheduleEnabled: true
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        var workCompletedHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        Title: "Morning Standup Summary",
                        CadenceType: HabitCadenceType.Daily,
                        StartDate: today
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        var personalHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        Title: "Evening Walk",
                        CadenceType: HabitCadenceType.Daily,
                        StartDate: today
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        var stack = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/routines",
                    new UpsertRoutineStackRequest(
                        Name: "Workday Shutdown",
                        ScheduleAsSingleBlock: true
                    )
                )
            ).Content.ReadFromJsonAsync<RoutineStackDto>()
        )!;
        var stackHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        Title: "Update Jira Board",
                        CadenceType: HabitCadenceType.Daily,
                        StartDate: today,
                        RoutineStackId: stack.Id
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        var startUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(9, 0), denverTz);
        var endUtc = DeterministicScheduler.LocalToUtc(today, new TimeOnly(9, 30), denverTz);

        var workConfirmed = await CreateBlockAsync(
            _client,
            "Work Inbox Zero",
            startUtc,
            endUtc,
            workHabit.Id
        );
        var workCompleted = await CreateBlockAsync(
            _client,
            "Work Completed Block",
            startUtc.AddHours(1),
            endUtc.AddHours(1),
            workCompletedHabit.Id
        );
        await _client.PostAsJsonAsync(
            $"/api/schedule/blocks/{workCompleted.Id}/complete",
            new CompleteScheduledBlockRequest()
        );

        var personalBlock = await CreateBlockAsync(
            _client,
            "Evening Walk",
            startUtc.AddHours(8),
            endUtc.AddHours(8),
            personalHabit.Id
        );

        // Sync workConfirmed to Google Calendar so we can assert DeleteCoachEventAsync runs on pass creation
        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest([workConfirmed.Id], SyncToGoogleCalendar: true)
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var syncedWork = (
            await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>()
        )!.Blocks.First(b => b.Id == workConfirmed.Id);
        Assert.IsFalse(string.IsNullOrWhiteSpace(syncedWork.ExternalGoogleEventId));

        // Seed a Proposed block and a Routine block directly via DbContext (and one legacy overdue Confirmed block later)
        Guid proposedWorkBlockId;
        Guid routineWorkBlockId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var proposedEntity = new App.Data.Entities.ScheduledBlock
            {
                Id = Guid.NewGuid(),
                UserId = auth.Id,
                HabitId = workHabit.Id,
                Title = "Work Inbox Zero (Proposed)",
                LocalDate = today.AddDays(1),
                StartUtc = startUtc.AddDays(1),
                EndUtc = endUtc.AddDays(1),
                Status = ScheduledBlockStatus.Proposed,
            };
            var routineEntity = new App.Data.Entities.ScheduledBlock
            {
                Id = Guid.NewGuid(),
                UserId = auth.Id,
                RoutineStackId = stack.Id,
                Title = "Workday Shutdown",
                LocalDate = today,
                StartUtc = startUtc.AddHours(7),
                EndUtc = endUtc.AddHours(7),
                Status = ScheduledBlockStatus.Confirmed,
            };
            proposedWorkBlockId = proposedEntity.Id;
            routineWorkBlockId = routineEntity.Id;
            db.ScheduledBlocks.AddRange(proposedEntity, routineEntity);
            await db.SaveChangesAsync();
        }

        // Create VacationPass covering workHabit + stackHabit across today..+3
        var passResp = await _client.PostAsJsonAsync(
            "/api/habits/vacation-passes",
            new UpsertVacationPassRequest(
                Title: "PTO Week",
                StartDate: today,
                EndDate: today.AddDays(3),
                AppliesToAllHabits: false,
                HabitIds: [workHabit.Id, workCompletedHabit.Id, stackHabit.Id]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, passResp.StatusCode);
        var createdPass = (await passResp.Content.ReadFromJsonAsync<VacationPassDto>())!;
        Assert.AreEqual(3, createdPass.RemovedScheduledBlocksCount);
        Assert.Contains(
            syncedWork.ExternalGoogleEventId!,
            _factory.FakeGoogleClient.DeletedCoachEventIds
        );

        var schedAfterPass = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=3"
            )
        )!;
        Assert.IsFalse(schedAfterPass.Blocks.Any(b => b.Id == workConfirmed.Id));
        Assert.IsFalse(schedAfterPass.Blocks.Any(b => b.Id == proposedWorkBlockId));
        Assert.IsFalse(schedAfterPass.Blocks.Any(b => b.Id == routineWorkBlockId));
        Assert.IsTrue(
            schedAfterPass.Blocks.Any(b => b.Id == workCompleted.Id),
            "Completed blocks must remain preserved in history."
        );
        Assert.IsTrue(
            schedAfterPass.Blocks.Any(b => b.Id == personalBlock.Id),
            "Non-paused habits must remain scheduled."
        );

        // Even if legacy Proposed or Confirmed blocks exist in the vacation range, GetSchedule hides Proposed suggestions
        // and RunOverdueBlockReminderPassAsync auto-reconciles paused overdue blocks without notifying the user.
        Guid legacyProposedId;
        Guid legacyOverdueId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var legacyProposed = new App.Data.Entities.ScheduledBlock
            {
                Id = Guid.NewGuid(),
                UserId = auth.Id,
                HabitId = workHabit.Id,
                Title = "Legacy Paused Suggestion",
                LocalDate = today,
                StartUtc = startUtc.AddHours(3),
                EndUtc = endUtc.AddHours(3),
                Status = ScheduledBlockStatus.Proposed,
            };
            var legacyOverdue = new App.Data.Entities.ScheduledBlock
            {
                Id = Guid.NewGuid(),
                UserId = auth.Id,
                HabitId = workHabit.Id,
                Title = "Legacy Paused Overdue",
                LocalDate = today,
                StartUtc = startUtc,
                EndUtc = endUtc,
                Status = ScheduledBlockStatus.Confirmed,
            };
            legacyProposedId = legacyProposed.Id;
            legacyOverdueId = legacyOverdue.Id;
            db.ScheduledBlocks.AddRange(legacyProposed, legacyOverdue);
            await db.SaveChangesAsync();
        }

        var schedWithLegacy = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.IsFalse(schedWithLegacy.Blocks.Any(b => b.Id == legacyProposedId));
        Assert.AreEqual(0, schedWithLegacy.ProposedCount);

        using (var scope = _factory.Services.CreateScope())
        {
            var sched = scope.ServiceProvider.GetRequiredService<IScheduleService>();
            var passRes = await sched.RunOverdueBlockReminderPassAsync(endUtc.AddMinutes(30));
            Assert.IsGreaterThanOrEqualTo(1, passRes.BlocksAutoReconciled);
            Assert.AreEqual(0, passRes.RemindersSent);
        }

        var feed = (await _client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications"))!;
        Assert.IsFalse(
            feed.Items.Any(n => n.Title.Contains("Legacy Paused Overdue", StringComparison.Ordinal))
        );
        var finalSched = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            ScheduledBlockStatus.Skipped,
            finalSched.Blocks.First(b => b.Id == legacyOverdueId).Status
        );
    }

    [TestMethod]
    public async Task CustomGoalTargetCalendar_RoutesMigratesSyncsSharesAndEnforcesPrivacy()
    {
        var ownerAuth = await RegisterAndAuthorizeAsync(
            _client,
            "customcal_owner@example.com",
            "customcalowner"
        );
        using var collabClient = _factory.CreateClient();
        var collabAuth = await RegisterAndAuthorizeAsync(
            collabClient,
            "customcal_collab@example.com",
            "customcalcollab"
        );

        var sharedCal = new GoogleCalendarListItemDto(
            "shared-partner-cal@group.calendar.google.com",
            "Partner Shared Workouts",
            "#7ae7bf",
            IsPrimary: false,
            IsCoachCalendar: false,
            AccessRole: "writer"
        );
        var readOnlyCal = new GoogleCalendarListItemDto(
            "readonly-holidays@group.calendar.google.com",
            "Holidays",
            "#9fe1e7",
            IsPrimary: false,
            IsCoachCalendar: false,
            AccessRole: "reader"
        );

        _factory.FakeGoogleClient.Calendars =
        [
            new("primary", "Personal", "#4285f4", true, false, "owner"),
            new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
            sharedCal,
            readOnlyCal,
        ];

        // Connect Google for owner & collaborator
        async Task ConnectGoogleAsync(HttpClient http)
        {
            var start = await http.PostAsJsonAsync("/api/calendar/google/start", new { });
            var startDto = (await start.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>())!;
            var query = new Uri(startDto.AuthorizationUrl!).Query;
            var state = Uri.UnescapeDataString(
                query.TrimStart('?').Split('&').First(p => p.StartsWith("state="))[
                    "state=".Length..
                ]
            );
            using var noRedirectClient = _factory.CreateClient(
                new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false,
                }
            );
            var cb = await noRedirectClient.GetAsync(
                $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=custom-code"
            );
            Assert.AreEqual(HttpStatusCode.Redirect, cb.StatusCode);
        }

        await ConnectGoogleAsync(_client);
        await ConnectGoogleAsync(collabClient);

        // Writable list excludes primary, Coach, and read-only calendars
        var writable = (
            await _client.GetFromJsonAsync<List<GoogleCalendarListItemDto>>(
                "/api/calendar/google/writable"
            )
        )!;
        Assert.HasCount(1, writable);
        Assert.AreEqual(sharedCal.Id, writable[0].Id);

        // Rejects primary, account email, unknown calendar, and reader calendar
        foreach (var badId in new[] { "primary", "user@gmail.com", "unknown-cal", readOnlyCal.Id })
        {
            var badResp = await _client.PostAsJsonAsync(
                "/api/goals",
                new UpsertGoalRequest("Bad Target Goal", TargetCalendarId: badId)
            );
            Assert.AreEqual(
                HttpStatusCode.BadRequest,
                badResp.StatusCode,
                $"Expected 400 for TargetCalendarId='{badId}'"
            );
        }

        // Owner creates a goal routed to existing shared writable calendar
        var today = await GetUserTodayAsync(_client);
        var goal = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/goals",
                    new UpsertGoalRequest("Partner Marathon", TargetCalendarId: sharedCal.Id)
                )
            ).Content.ReadFromJsonAsync<GoalDto>()
        )!;
        Assert.AreEqual(sharedCal.Id, goal.TargetCalendarId);
        Assert.AreEqual(sharedCal.Summary, goal.TargetCalendarName);

        var habit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest("Long Run", GoalId: goal.Id, EstimatedMinutes: 45)
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;
        var milestone = (
            await (
                await _client.PostAsJsonAsync(
                    $"/api/goals/{goal.Id}/milestones",
                    new UpsertGoalMilestoneRequest(
                        "Buy race shoes",
                        DueDate: today,
                        EstimatedMinutes: 30
                    )
                )
            ).Content.ReadFromJsonAsync<GoalMilestoneDto>()
        )!;

        // Create & confirm habit and milestone blocks -> routed to sharedCal.Id
        var startUtc = DateTimeOffset.UtcNow.Date.AddHours(14);
        var habitBlock = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/schedule/blocks",
                    new CreateOrUpdateBlockRequest(
                        "Long Run",
                        startUtc,
                        startUtc.AddMinutes(45),
                        HabitId: habit.Id
                    )
                )
            ).Content.ReadFromJsonAsync<ScheduledBlockDto>()
        )!;
        var msBlock = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/schedule/blocks",
                    new CreateOrUpdateBlockRequest(
                        "Buy race shoes",
                        startUtc.AddHours(2),
                        startUtc.AddHours(2).AddMinutes(30),
                        GoalMilestoneId: milestone.Id
                    )
                )
            ).Content.ReadFromJsonAsync<ScheduledBlockDto>()
        )!;
        Assert.AreEqual(sharedCal.Summary, habitBlock.TargetCalendarName);
        Assert.AreEqual(sharedCal.Summary, msBlock.TargetCalendarName);

        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(
                BlockIds: [habitBlock.Id, msBlock.Id],
                SyncToGoogleCalendar: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmed = (await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>())!;
        var syncedHabitBlock = confirmed.Blocks.First(b => b.Id == habitBlock.Id);
        var syncedMsBlock = confirmed.Blocks.First(b => b.Id == msBlock.Id);
        Assert.AreEqual(sharedCal.Id, syncedHabitBlock.ExternalGoogleCalendarId);
        Assert.AreEqual(sharedCal.Summary, syncedHabitBlock.TargetCalendarName);
        Assert.AreEqual(sharedCal.Id, syncedMsBlock.ExternalGoogleCalendarId);

        // Two-way sync on custom calendar: move habit block time, leave non-Coach event alone
        var movedStart = startUtc.AddHours(1);
        _factory.FakeGoogleClient.EventsByCalendarId[sharedCal.Id] =
        [
            new GoogleExternalEventItem(
                syncedHabitBlock.ExternalGoogleEventId!,
                sharedCal.Id,
                "Long Run",
                movedStart,
                movedStart.AddMinutes(45),
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                "partner-non-coach-evt-1",
                sharedCal.Id,
                "Partner Dentist",
                startUtc.AddHours(4),
                startUtc.AddHours(5),
                false,
                ExternalEventBusyState.Busy
            ),
            new GoogleExternalEventItem(
                syncedMsBlock.ExternalGoogleEventId!,
                sharedCal.Id,
                "Buy race shoes",
                startUtc.AddHours(2),
                startUtc.AddHours(2).AddMinutes(30),
                false,
                ExternalEventBusyState.Busy
            ),
        ];

        var syncResp = await _client.PostAsync("/api/calendar/sync", null);
        Assert.AreEqual(HttpStatusCode.OK, syncResp.StatusCode);
        var syncResult = (await syncResp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;
        Assert.AreEqual(1, syncResult.BlocksUpdatedFromGoogle);

        var schedAfterSync = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={syncedHabitBlock.LocalDate:yyyy-MM-dd}&days=1"
            )
        )!;
        var movedBlock = schedAfterSync.Blocks.First(b => b.Id == habitBlock.Id);
        Assert.AreEqual(movedStart, movedBlock.StartUtc);
        Assert.IsFalse(
            _factory.FakeGoogleClient.DeletedEvents.Any(d => d.EventId == "partner-non-coach-evt-1")
        );

        // Create & share a brand-new custom Google Calendar (success + warning fallback)
        var createdCalResp = await _client.PostAsJsonAsync(
            "/api/calendar/google/calendars",
            new CreateCustomGoogleCalendarRequest(
                "Coach — Marathon Crew",
                ShareWithEmail: "partner@example.com",
                ShareRole: "writer",
                IncludeInGoalOnlyConflicts: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createdCalResp.StatusCode);
        var createdCal = (
            await createdCalResp.Content.ReadFromJsonAsync<CreatedGoogleCalendarDto>()
        )!;
        Assert.IsTrue(createdCal.WasShared);
        Assert.AreEqual("partner@example.com", createdCal.SharedWithEmail);
        Assert.IsNull(createdCal.ShareWarning);

        // Share failure returns 201 with ShareWarning instead of failing calendar creation
        _factory.FakeGoogleClient.ShareException = new DomainValidationException(
            "ACL quota exceeded",
            "Google ACL error"
        );
        var warnedCalResp = await _client.PostAsJsonAsync(
            "/api/calendar/google/calendars",
            new CreateCustomGoogleCalendarRequest(
                "Coach — Backup Cal",
                ShareWithEmail: "other@example.com"
            )
        );
        _factory.FakeGoogleClient.ShareException = null;
        Assert.AreEqual(HttpStatusCode.Created, warnedCalResp.StatusCode);
        var warnedCal = (
            await warnedCalResp.Content.ReadFromJsonAsync<CreatedGoogleCalendarDto>()
        )!;
        Assert.IsFalse(warnedCal.WasShared);
        Assert.IsNotNull(warnedCal.ShareWarning);

        // Switching goal TargetCalendarId migrates already-synced blocks (create on new, delete from old)
        var oldHabitEventId = syncedHabitBlock.ExternalGoogleEventId!;
        var updateGoalResp = await _client.PutAsJsonAsync(
            $"/api/goals/{goal.Id}",
            new UpsertGoalRequest("Partner Marathon", TargetCalendarId: createdCal.Calendar.Id)
        );
        Assert.AreEqual(HttpStatusCode.OK, updateGoalResp.StatusCode);

        var schedAfterMigrate = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={syncedHabitBlock.LocalDate:yyyy-MM-dd}&days=1"
            )
        )!;
        var migratedHabitBlock = schedAfterMigrate.Blocks.First(b => b.Id == habitBlock.Id);
        Assert.AreEqual(createdCal.Calendar.Id, migratedHabitBlock.ExternalGoogleCalendarId);
        Assert.AreNotEqual(oldHabitEventId, migratedHabitBlock.ExternalGoogleEventId);
        Assert.IsTrue(
            _factory.FakeGoogleClient.DeletedEvents.Any(d =>
                d.CalendarId == sharedCal.Id && d.EventId == oldHabitEventId
            )
        );

        // Unlinking habit from goal migrates its synced block back to default Coach calendar
        var oldMigratedEventId = migratedHabitBlock.ExternalGoogleEventId!;
        var unlinkResp = await _client.PutAsJsonAsync(
            $"/api/habits/{habit.Id}",
            new UpsertHabitRequest("Long Run", GoalId: null, EstimatedMinutes: 45)
        );
        Assert.AreEqual(HttpStatusCode.OK, unlinkResp.StatusCode);

        var schedAfterUnlink = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={syncedHabitBlock.LocalDate:yyyy-MM-dd}&days=1"
            )
        )!;
        var returnedHabitBlock = schedAfterUnlink.Blocks.First(b => b.Id == habitBlock.Id);
        Assert.AreEqual("coach-sub-cal-123", returnedHabitBlock.ExternalGoogleCalendarId);
        Assert.IsTrue(
            _factory.FakeGoogleClient.DeletedEvents.Any(d =>
                d.CalendarId == createdCal.Calendar.Id && d.EventId == oldMigratedEventId
            )
        );

        // Shared Goal privacy: collaborator's TargetCalendarId is independent from owner's
        var invite = (
            await (
                await _client.PostAsJsonAsync(
                    $"/api/sharing/goals/{goal.Id}/invite",
                    new InviteShareMemberRequest(collabAuth.Username, ShareRole.Collaborator)
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (
                await collabClient.PostAsJsonAsync(
                    $"/api/sharing/invitations/{invite.ShareId}/respond",
                    new RespondToShareInvitationRequest(SharedItemType.Goal, true)
                )
            ).StatusCode
        );

        var collabGoalBefore = (
            await collabClient.GetFromJsonAsync<GoalDto>($"/api/goals/{goal.Id}")
        )!;
        Assert.IsNull(collabGoalBefore.TargetCalendarId);

        var collabUpdateResp = await collabClient.PutAsJsonAsync(
            $"/api/goals/{goal.Id}",
            new UpsertGoalRequest("Partner Marathon", TargetCalendarId: sharedCal.Id)
        );
        Assert.AreEqual(HttpStatusCode.OK, collabUpdateResp.StatusCode);
        var collabGoalAfter = (
            await collabClient.GetFromJsonAsync<GoalDto>($"/api/goals/{goal.Id}")
        )!;
        Assert.AreEqual(sharedCal.Id, collabGoalAfter.TargetCalendarId);

        var ownerGoalAfter = (await _client.GetFromJsonAsync<GoalDto>($"/api/goals/{goal.Id}"))!;
        Assert.AreEqual(createdCal.Calendar.Id, ownerGoalAfter.TargetCalendarId);

        Assert.IsNotNull(ownerAuth);
    }

    [TestMethod]
    public async Task CustomHabitTargetCalendar_StandaloneOverrideMigrationAndSharedPrivacy()
    {
        await RegisterAndAuthorizeAsync(_client, "habitcal_owner@example.com", "habitcalowner");
        using var collabClient = _factory.CreateClient();
        var collabAuth = await RegisterAndAuthorizeAsync(
            collabClient,
            "habitcal_collab@example.com",
            "habitcalcollab"
        );

        var sharedCal = new GoogleCalendarListItemDto(
            "shared-habit-cal@group.calendar.google.com",
            "Shared Accountability",
            "#7ae7bf",
            IsPrimary: false,
            IsCoachCalendar: false,
            AccessRole: "writer"
        );
        var goalCal = new GoogleCalendarListItemDto(
            "goal-custom-cal@group.calendar.google.com",
            "Fitness Goal Cal",
            "#a4bdfc",
            IsPrimary: false,
            IsCoachCalendar: false,
            AccessRole: "owner"
        );
        var readOnlyCal = new GoogleCalendarListItemDto(
            "readonly-cal@group.calendar.google.com",
            "Read Only",
            "#9fe1e7",
            IsPrimary: false,
            IsCoachCalendar: false,
            AccessRole: "reader"
        );

        _factory.FakeGoogleClient.Calendars =
        [
            new("primary", "Personal", "#4285f4", true, false, "owner"),
            new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
            sharedCal,
            goalCal,
            readOnlyCal,
        ];

        async Task ConnectGoogleAsync(HttpClient http)
        {
            var start = await http.PostAsJsonAsync("/api/calendar/google/start", new { });
            var startDto = (await start.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>())!;
            var query = new Uri(startDto.AuthorizationUrl!).Query;
            var state = Uri.UnescapeDataString(
                query.TrimStart('?').Split('&').First(p => p.StartsWith("state="))[
                    "state=".Length..
                ]
            );
            using var noRedirectClient = _factory.CreateClient(
                new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false,
                }
            );
            var cb = await noRedirectClient.GetAsync(
                $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=hab-cal-code"
            );
            Assert.AreEqual(HttpStatusCode.Redirect, cb.StatusCode);
        }

        await ConnectGoogleAsync(_client);
        await ConnectGoogleAsync(collabClient);

        // Reject primary & reader calendars on standalone habit create
        foreach (var badId in new[] { "primary", "user@gmail.com", readOnlyCal.Id })
        {
            var badResp = await _client.PostAsJsonAsync(
                "/api/habits",
                new UpsertHabitRequest("Bad Target Habit", TargetCalendarId: badId)
            );
            Assert.AreEqual(HttpStatusCode.BadRequest, badResp.StatusCode);
        }

        // 1. Standalone habit assigned to existing shared writable calendar
        var standaloneHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        "Evening Walk",
                        EstimatedMinutes: 30,
                        TargetCalendarId: sharedCal.Id
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;
        Assert.AreEqual(sharedCal.Id, standaloneHabit.TargetCalendarId);
        Assert.AreEqual(sharedCal.Summary, standaloneHabit.TargetCalendarName);

        var startUtc = DateTimeOffset.UtcNow.Date.AddHours(17);
        var block = await CreateBlockAsync(
            _client,
            "Evening Walk",
            startUtc,
            startUtc.AddMinutes(30),
            standaloneHabit.Id
        );
        Assert.AreEqual(sharedCal.Summary, block.TargetCalendarName);

        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(BlockIds: [block.Id], SyncToGoogleCalendar: true)
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmedBlock = (
            await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>()
        )!.Blocks.First(b => b.Id == block.Id);
        Assert.AreEqual(sharedCal.Id, confirmedBlock.ExternalGoogleCalendarId);
        Assert.AreEqual(sharedCal.Summary, confirmedBlock.TargetCalendarName);

        // Two-way sync moves standalone habit block on sharedCal
        var movedStart = startUtc.AddHours(1);
        _factory.FakeGoogleClient.EventsByCalendarId[sharedCal.Id] =
        [
            new GoogleExternalEventItem(
                confirmedBlock.ExternalGoogleEventId!,
                sharedCal.Id,
                "Evening Walk",
                movedStart,
                movedStart.AddMinutes(30),
                false,
                ExternalEventBusyState.Busy
            ),
        ];
        var syncResp = await _client.PostAsync("/api/calendar/sync", null);
        Assert.AreEqual(HttpStatusCode.OK, syncResp.StatusCode);
        var syncResult = (await syncResp.Content.ReadFromJsonAsync<CalendarSyncResultDto>())!;
        Assert.AreEqual(1, syncResult.BlocksUpdatedFromGoogle);

        // 2. Create custom calendar & switch standalone habit to it -> migrates block
        var createdCal = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/calendar/google/calendars",
                    new CreateCustomGoogleCalendarRequest(
                        "Coach — Walking Buddy",
                        ShareWithEmail: "buddy@example.com"
                    )
                )
            ).Content.ReadFromJsonAsync<CreatedGoogleCalendarDto>()
        )!;
        var oldEventId = confirmedBlock.ExternalGoogleEventId!;
        var updateHabitResp = await _client.PutAsJsonAsync(
            $"/api/habits/{standaloneHabit.Id}",
            new UpsertHabitRequest(
                "Evening Walk",
                EstimatedMinutes: 30,
                TargetCalendarId: createdCal.Calendar.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateHabitResp.StatusCode);

        var schedAfterSwitch = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={confirmedBlock.LocalDate:yyyy-MM-dd}&days=1"
            )
        )!;
        var migratedBlock = schedAfterSwitch.Blocks.First(b => b.Id == block.Id);
        Assert.AreEqual(createdCal.Calendar.Id, migratedBlock.ExternalGoogleCalendarId);
        Assert.AreNotEqual(oldEventId, migratedBlock.ExternalGoogleEventId);
        Assert.IsTrue(
            _factory.FakeGoogleClient.DeletedEvents.Any(d =>
                d.CalendarId == sharedCal.Id && d.EventId == oldEventId
            )
        );

        // Reset standalone habit back to default Coach (TargetCalendarId: null)
        var resetResp = await _client.PutAsJsonAsync(
            $"/api/habits/{standaloneHabit.Id}",
            new UpsertHabitRequest("Evening Walk", EstimatedMinutes: 30, TargetCalendarId: null)
        );
        Assert.AreEqual(HttpStatusCode.OK, resetResp.StatusCode);
        var schedAfterReset = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={confirmedBlock.LocalDate:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            "coach-sub-cal-123",
            schedAfterReset.Blocks.First(b => b.Id == block.Id).ExternalGoogleCalendarId
        );

        // 3. Goal-linked habit can override Goal's custom calendar back to default Coach, and null re-inherits Goal
        var customGoal = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/goals",
                    new UpsertGoalRequest("Stay Fit", TargetCalendarId: goalCal.Id)
                )
            ).Content.ReadFromJsonAsync<GoalDto>()
        )!;
        var overrideHabit = (
            await (
                await _client.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        "Morning Mobility",
                        GoalId: customGoal.Id,
                        EstimatedMinutes: 20,
                        TargetCalendarId: "coach-sub-cal-123"
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;
        Assert.AreEqual("coach-sub-cal-123", overrideHabit.TargetCalendarId);

        var overrideBlock = await CreateBlockAsync(
            _client,
            "Morning Mobility",
            startUtc.AddHours(3),
            startUtc.AddHours(3).AddMinutes(20),
            overrideHabit.Id
        );
        var overrideConfirm = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(
                BlockIds: [overrideBlock.Id],
                SyncToGoogleCalendar: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, overrideConfirm.StatusCode);
        var syncedOverride = (
            await overrideConfirm.Content.ReadFromJsonAsync<DayScheduleDto>()
        )!.Blocks.First(b => b.Id == overrideBlock.Id);
        Assert.AreEqual("coach-sub-cal-123", syncedOverride.ExternalGoogleCalendarId);
        Assert.IsNull(syncedOverride.TargetCalendarName);

        // Clear habit override (null) -> re-inherits goalCal
        await _client.PutAsJsonAsync(
            $"/api/habits/{overrideHabit.Id}",
            new UpsertHabitRequest(
                "Morning Mobility",
                GoalId: customGoal.Id,
                EstimatedMinutes: 20,
                TargetCalendarId: null
            )
        );
        var schedAfterReinherit = (
            await _client.GetFromJsonAsync<DayScheduleDto>(
                $"/api/schedule?startDate={syncedOverride.LocalDate:yyyy-MM-dd}&days=1"
            )
        )!;
        Assert.AreEqual(
            goalCal.Id,
            schedAfterReinherit.Blocks.First(b => b.Id == overrideBlock.Id).ExternalGoogleCalendarId
        );

        // 4. Shared habit privacy: owner and collaborator have independent custom calendars
        var invite = (
            await (
                await _client.PostAsJsonAsync(
                    $"/api/sharing/habits/{standaloneHabit.Id}/invite",
                    new InviteShareMemberRequest(collabAuth.Username, ShareRole.Collaborator)
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (
                await collabClient.PostAsJsonAsync(
                    $"/api/sharing/invitations/{invite.ShareId}/respond",
                    new RespondToShareInvitationRequest(SharedItemType.Habit, true)
                )
            ).StatusCode
        );

        await _client.PutAsJsonAsync(
            $"/api/habits/{standaloneHabit.Id}",
            new UpsertHabitRequest(
                "Evening Walk",
                EstimatedMinutes: 30,
                TargetCalendarId: createdCal.Calendar.Id
            )
        );
        var collabBefore = (
            await collabClient.GetFromJsonAsync<HabitDto>($"/api/habits/{standaloneHabit.Id}")
        )!;
        Assert.IsNull(collabBefore.TargetCalendarId);

        var collabUpdate = await collabClient.PutAsJsonAsync(
            $"/api/habits/{standaloneHabit.Id}",
            new UpsertHabitRequest(
                "Evening Walk",
                EstimatedMinutes: 30,
                TargetCalendarId: sharedCal.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, collabUpdate.StatusCode);

        var collabAfter = (
            await collabClient.GetFromJsonAsync<HabitDto>($"/api/habits/{standaloneHabit.Id}")
        )!;
        var ownerAfter = (
            await _client.GetFromJsonAsync<HabitDto>($"/api/habits/{standaloneHabit.Id}")
        )!;
        Assert.AreEqual(sharedCal.Id, collabAfter.TargetCalendarId);
        Assert.AreEqual(createdCal.Calendar.Id, ownerAfter.TargetCalendarId);
    }

    [TestMethod]
    public async Task GoogleOAuth_ReconnectInPlace_ClearsErrorPreservesSelectionsAndBlockLinks_AndLogsFailures()
    {
        var auth = await RegisterAndAuthorizeAsync(
            _client,
            "reconnect@example.com",
            "reconnectuser"
        );

        _factory.FakeGoogleClient.Calendars =
        [
            new("primary", "Personal", "#4285f4", true, false, "owner"),
            new("partner@gmail.com", "Partner", "#7bd148", false, false, "reader"),
            new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
        ];
        _factory.FakeGoogleClient.NextAccessToken = "initial-access-token";
        _factory.FakeGoogleClient.NextRefreshToken = "initial-refresh-token";

        // 1. Initial Google OAuth connection
        var startResp = await _client.PostAsJsonAsync("/api/calendar/google/start", new { });
        Assert.AreEqual(HttpStatusCode.OK, startResp.StatusCode);
        var startDto = await startResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        var state = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(startDto!.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var cbResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(state)}&code=initial-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, cbResp.StatusCode);

        // 2. Select extra read + goal-only calendar
        var selectResp = await _client.PutAsJsonAsync(
            "/api/calendar/google/calendars",
            new UpdateSelectedCalendarsRequest(
                ["primary", "partner@gmail.com"],
                ["partner@gmail.com"]
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, selectResp.StatusCode);

        // 3. Seed an external Google event + a confirmed/synced Coach block
        var today = await GetUserTodayAsync(_client);
        var meetingStart = new DateTimeOffset(
            today.Year,
            today.Month,
            today.Day,
            15,
            0,
            0,
            TimeSpan.Zero
        );
        _factory.FakeGoogleClient.EventsByCalendarId["primary"] =
        [
            new GoogleExternalEventItem(
                "stale-ext-1",
                "primary",
                "Stale Meeting",
                meetingStart,
                meetingStart.AddHours(1),
                false,
                ExternalEventBusyState.Busy
            ),
        ];

        var habitResp = await _client.PostAsJsonAsync(
            "/api/habits",
            new UpsertHabitRequest(Title: "Morning Focus", EstimatedMinutes: 30)
        );
        Assert.AreEqual(HttpStatusCode.Created, habitResp.StatusCode);
        var habit = (await habitResp.Content.ReadFromJsonAsync<HabitDto>())!;

        var block = await CreateBlockAsync(
            _client,
            "Morning Focus",
            meetingStart.AddHours(2),
            meetingStart.AddHours(2.5),
            habit.Id
        );
        var confirmResp = await _client.PostAsJsonAsync(
            "/api/schedule/confirm",
            new ConfirmScheduleBlocksRequest(BlockIds: [block.Id], SyncToGoogleCalendar: true)
        );
        Assert.AreEqual(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmedSched = await confirmResp.Content.ReadFromJsonAsync<DayScheduleDto>();
        var syncedBlockBefore = confirmedSched!.Blocks.First(b => b.Id == block.Id);
        Assert.AreEqual(ScheduledBlockStatus.Synced, syncedBlockBefore.Status);
        Assert.IsFalse(string.IsNullOrWhiteSpace(syncedBlockBefore.ExternalGoogleEventId));

        // Add enabled ICS feed so both Google and ICS failures are exercised
        var createIcsResp = await _client.PostAsJsonAsync(
            "/api/calendar/ics",
            new CreateIcsSubscriptionRequest(
                "Failing Feed",
                "https://calendar.example.com/private/failing.ics"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createIcsResp.StatusCode);

        var initialSyncResp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, initialSyncResp.StatusCode);
        var schedWithStale = await _client.GetFromJsonAsync<DayScheduleDto>(
            $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
        );
        Assert.IsTrue(schedWithStale!.ExternalEvents.Any(e => e.Title == "Stale Meeting"));

        // 4. Simulate expired Google refresh token (HTTP 400 invalid_grant) + ICS failure
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var conn = await db.CalendarConnections.FirstAsync(c => c.UserId == auth.Id);
            conn.TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-10);
            await db.SaveChangesAsync();
        }

        var refreshEx = new DomainValidationException(
            "Failed to exchange Google OAuth token (HTTP 400): invalid_grant",
            "Google Calendar request failed"
        );
        var icsEx = new DomainValidationException(
            "Calendar feed returned HTTP 500.",
            "ICS download failed"
        );
        _factory.FakeGoogleClient.RefreshException = refreshEx;
        _factory.FakeIcsClient.FetchException = icsEx;
        _factory.LogProvider.Clear();

        var failedSyncResp = await _client.PostAsJsonAsync("/api/calendar/sync", new { });
        Assert.AreEqual(HttpStatusCode.OK, failedSyncResp.StatusCode);
        var failedSyncResult =
            await failedSyncResp.Content.ReadFromJsonAsync<CalendarSyncResultDto>();
        Assert.IsNotNull(failedSyncResult);
        Assert.IsTrue(failedSyncResult.Warnings.Any(w => w.Contains("invalid_grant")));
        Assert.IsTrue(failedSyncResult.Warnings.Any(w => w.Contains("HTTP 500")));

        var errorStatus = await _client.GetFromJsonAsync<CalendarConnectionDto>(
            "/api/calendar/status"
        );
        Assert.IsNotNull(errorStatus);
        Assert.IsTrue(errorStatus.IsConnected);
        StringAssert.Contains(errorStatus.LastError, "invalid_grant");

        // Verify Error logs (with Exception) were emitted via ILogger (which Lenser captures)
        var capturedLogs = _factory.LogProvider.Snapshot();
        Assert.IsTrue(
            capturedLogs.Any(l =>
                l.Level == LogLevel.Error
                && l.Category == typeof(App.Data.Services.CalendarIntegrationService).FullName
                && l.Exception == refreshEx
            ),
            "Expected CalendarIntegrationService to emit LogLevel.Error with the Google token refresh exception."
        );
        Assert.IsTrue(
            capturedLogs.Any(l =>
                l.Level == LogLevel.Error
                && l.Category == typeof(App.Data.Services.CalendarIntegrationService).FullName
                && l.Exception == icsEx
            ),
            "Expected CalendarIntegrationService to emit LogLevel.Error with the ICS sync exception."
        );

        // Stale event remains while sync is failing
        var stillStaleSched = await _client.GetFromJsonAsync<DayScheduleDto>(
            $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
        );
        Assert.IsTrue(stillStaleSched!.ExternalEvents.Any(e => e.Title == "Stale Meeting"));

        // 5. Reconnect in place WITHOUT disconnecting -> clears error, updates tokens, preserves selections & block links
        _factory.FakeGoogleClient.RefreshException = null;
        _factory.FakeIcsClient.FetchException = null;
        _factory.FakeGoogleClient.EventsByCalendarId["primary"] = [];
        _factory.FakeGoogleClient.NextAccessToken = "reconnected-access-token";
        _factory.FakeGoogleClient.NextRefreshToken = "reconnected-refresh-token";

        var reconnectStartResp = await _client.PostAsJsonAsync(
            "/api/calendar/google/start",
            new { }
        );
        Assert.AreEqual(HttpStatusCode.OK, reconnectStartResp.StatusCode);
        var reconnectStartDto =
            await reconnectStartResp.Content.ReadFromJsonAsync<GoogleOAuthStartResponse>();
        var reconnectState = Microsoft
            .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                new Uri(reconnectStartDto!.AuthorizationUrl!).Query
            )["state"]
            .ToString();
        var reconnectCbResp = await _client.GetAsync(
            $"/api/calendar/google/callback?state={Uri.EscapeDataString(reconnectState)}&code=reconnect-code"
        );
        Assert.AreEqual(HttpStatusCode.Redirect, reconnectCbResp.StatusCode);
        StringAssert.Contains(
            reconnectCbResp.Headers.Location?.ToString() ?? "",
            "/settings?tab=calendar&connected=true"
        );

        var recoveredStatus = await _client.GetFromJsonAsync<CalendarConnectionDto>(
            "/api/calendar/status"
        );
        Assert.IsNotNull(recoveredStatus);
        Assert.IsTrue(recoveredStatus.IsConnected);
        Assert.IsNull(recoveredStatus.LastError);
        CollectionAssert.AreEquivalent(
            new[] { "primary", "partner@gmail.com" },
            recoveredStatus.SelectedReadCalendarIds.ToList()
        );
        CollectionAssert.AreEquivalent(
            new[] { "partner@gmail.com" },
            (recoveredStatus.GoalOnlyCalendarIds ?? []).ToList()
        );

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var protector = scope.ServiceProvider.GetRequiredService<ICalendarSecretProtector>();
            var conn = await db.CalendarConnections.FirstAsync(c => c.UserId == auth.Id);
            Assert.AreEqual(
                "reconnected-access-token",
                protector.Unprotect(conn.EncryptedAccessToken!)
            );
            Assert.AreEqual(
                "reconnected-refresh-token",
                protector.Unprotect(conn.EncryptedRefreshToken!)
            );

            var dbBlock = await db.ScheduledBlocks.FirstAsync(b => b.Id == block.Id);
            Assert.AreEqual(ScheduledBlockStatus.Synced, dbBlock.Status);
            Assert.AreEqual(syncedBlockBefore.ExternalGoogleEventId, dbBlock.ExternalGoogleEventId);
            Assert.AreEqual("coach-sub-cal-123", dbBlock.ExternalGoogleCalendarId);
        }

        var refreshedSched = await _client.GetFromJsonAsync<DayScheduleDto>(
            $"/api/schedule?startDate={today:yyyy-MM-dd}&days=1"
        );
        Assert.IsFalse(refreshedSched!.ExternalEvents.Any(e => e.Title == "Stale Meeting"));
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
        public TestLoggerProvider LogProvider { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("GoogleCalendar:ClientId", "test-google-client-id");
            builder.UseSetting("GoogleCalendar:ClientSecret", "test-google-client-secret");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IGoogleCalendarClient>();
                services.RemoveAll<IIcsFeedClient>();
                services.RemoveAll<ILoggerFactory>();
                services.AddSingleton<IGoogleCalendarClient>(FakeGoogleClient);
                services.AddSingleton<IIcsFeedClient>(FakeIcsClient);
                services.AddLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddProvider(LogProvider);
                    logging.SetMinimumLevel(LogLevel.Information);
                });
            });
        }
    }

    private sealed record CapturedLogEntry(
        string Category,
        LogLevel Level,
        string Message,
        Exception? Exception
    );

    private sealed class TestLoggerProvider : ILoggerProvider
    {
        private readonly Lock _lock = new();
        private readonly List<CapturedLogEntry> _entries = [];

        public ILogger CreateLogger(string categoryName) => new TestLogger(categoryName, this);

        public void Dispose() { }

        public void Clear()
        {
            lock (_lock)
            {
                _entries.Clear();
            }
        }

        public IReadOnlyList<CapturedLogEntry> Snapshot()
        {
            lock (_lock)
            {
                return _entries.ToList();
            }
        }

        private void Record(CapturedLogEntry entry)
        {
            lock (_lock)
            {
                _entries.Add(entry);
            }
        }

        private sealed class TestLogger(string categoryName, TestLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (!IsEnabled(logLevel))
                {
                    return;
                }

                owner.Record(
                    new CapturedLogEntry(
                        categoryName,
                        logLevel,
                        formatter(state, exception),
                        exception
                    )
                );
            }
        }
    }

    private sealed class FakeGoogleCalendarClient : IGoogleCalendarClient
    {
        public List<string> UpsertCalendarIds { get; } = [];
        public List<(string CalendarId, GoogleCalendarEventInput Input)> UpsertedEvents { get; } =
        [];

        public IReadOnlyList<GoogleCalendarListItemDto> Calendars { get; set; } =
        [
            new("primary", "Personal", "#4285f4", true, false, "owner"),
            new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
        ];

        public Dictionary<
            string,
            IReadOnlyList<GoogleExternalEventItem>
        > EventsByCalendarId { get; } = [];

        public Dictionary<string, GoogleExternalEventItem> CoachEventsById { get; } = [];

        public HashSet<string> DeletedCoachEventIds { get; } = new(StringComparer.Ordinal);

        public List<(string CalendarId, string EventId)> DeletedEvents { get; } = [];

        public List<(string CalendarId, string Email, string Role)> SharedAcls { get; } = [];

        public Exception? ShareException { get; set; }

        public Exception? RefreshException { get; set; }

        public string NextAccessToken { get; set; } = "fake-access-token";

        public string NextRefreshToken { get; set; } = "fake-refresh-token";

        public TimeZoneInfo? LastListEventsTimeZone { get; private set; }

        public string BuildAuthorizationUrl(string redirectUri, string stateToken) =>
            $"https://accounts.google.com/o/oauth2/v2/auth?client_id=test&redirect_uri={Uri.EscapeDataString(redirectUri)}&state={Uri.EscapeDataString(stateToken)}";

        public Task<GoogleTokenSet> ExchangeCodeAsync(
            string code,
            string redirectUri,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult(
                new GoogleTokenSet(
                    NextAccessToken,
                    NextRefreshToken,
                    DateTimeOffset.UtcNow.AddHours(1),
                    "user@gmail.com"
                )
            );

        public Task<GoogleTokenSet> RefreshAccessTokenAsync(
            string refreshToken,
            CancellationToken cancellationToken = default
        )
        {
            if (RefreshException is not null)
            {
                throw RefreshException;
            }

            return Task.FromResult(
                new GoogleTokenSet(
                    "fake-refreshed-access-token",
                    refreshToken,
                    DateTimeOffset.UtcNow.AddHours(1),
                    "user@gmail.com"
                )
            );
        }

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
            TimeZoneInfo? userTimeZone = null,
            CancellationToken cancellationToken = default
        )
        {
            LastListEventsTimeZone = userTimeZone;
            return Task.FromResult<IReadOnlyList<GoogleExternalEventItem>>(
                EventsByCalendarId.TryGetValue(calendarId, out var events) ? events : []
            );
        }

        public Task<GoogleExternalEventItem?> GetCoachEventAsync(
            string accessToken,
            string coachCalendarId,
            string externalEventId,
            TimeZoneInfo? userTimeZone = null,
            CancellationToken cancellationToken = default
        )
        {
            if (DeletedCoachEventIds.Contains(externalEventId))
            {
                return Task.FromResult<GoogleExternalEventItem?>(null);
            }

            return Task.FromResult(
                CoachEventsById.TryGetValue(externalEventId, out var ev) ? ev : null
            );
        }

        public Task<string> UpsertCoachEventAsync(
            string accessToken,
            string coachCalendarId,
            GoogleCalendarEventInput input,
            CancellationToken cancellationToken = default
        )
        {
            UpsertCalendarIds.Add(coachCalendarId);
            UpsertedEvents.Add((coachCalendarId, input));
            var id = input.ExistingEventId ?? $"gevt_{Guid.NewGuid():N}";
            DeletedCoachEventIds.Remove(id);
            CoachEventsById[id] = new GoogleExternalEventItem(
                id,
                coachCalendarId,
                input.Summary,
                input.StartUtc,
                input.EndUtc,
                false,
                ExternalEventBusyState.Busy
            );
            return Task.FromResult(id);
        }

        public Task<GoogleCalendarListItemDto> CreateSecondaryCalendarAsync(
            string accessToken,
            string summary,
            string? description,
            string timeZoneId,
            CancellationToken cancellationToken = default
        )
        {
            var item = new GoogleCalendarListItemDto(
                $"custom-cal-{Guid.NewGuid():N}",
                summary,
                "#b99aff",
                IsPrimary: false,
                IsCoachCalendar: false,
                AccessRole: "owner"
            );
            Calendars = [.. Calendars, item];
            return Task.FromResult(item);
        }

        public Task ShareCalendarWithUserAsync(
            string accessToken,
            string calendarId,
            string userEmail,
            string role = "writer",
            CancellationToken cancellationToken = default
        )
        {
            if (ShareException is not null)
            {
                throw ShareException;
            }

            SharedAcls.Add((calendarId, userEmail, role));
            return Task.CompletedTask;
        }

        public Task DeleteCoachEventAsync(
            string accessToken,
            string coachCalendarId,
            string externalEventId,
            CancellationToken cancellationToken = default
        )
        {
            CoachEventsById.Remove(externalEventId);
            DeletedCoachEventIds.Add(externalEventId);
            DeletedEvents.Add((coachCalendarId, externalEventId));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeIcsFeedClient : IIcsFeedClient
    {
        public string NextIcsPayload { get; set; } = "BEGIN:VCALENDAR\nEND:VCALENDAR";

        public Exception? FetchException { get; set; }

        public Task<string> FetchIcsAsync(
            string feedUrl,
            CancellationToken cancellationToken = default
        )
        {
            if (FetchException is not null)
            {
                throw FetchException;
            }

            return Task.FromResult(NextIcsPayload);
        }
    }
}
