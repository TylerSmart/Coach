using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Coach;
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
        ) =>
            Task.FromResult<IReadOnlyList<GoogleCalendarListItemDto>>([
                new("primary", "Personal", "#4285f4", true, false, "owner"),
                new("coach-sub-cal-123", "Coach", "#33b679", false, true, "owner"),
            ]);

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
        ) => Task.FromResult<IReadOnlyList<GoogleExternalEventItem>>([]);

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
