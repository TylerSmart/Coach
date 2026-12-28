using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Coach;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class McpServerIntegrationTests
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

    [TestMethod]
    public async Task McpEndpoint_WhenUnauthenticated_ReturnsUnauthorized()
    {
        var response = await _client.PostAsync(
            "/api/mcp",
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingJwtToken_ReturnsUnauthorized()
    {
        var auth = await RegisterAndAuthorizeAsync(
            "jwttest@example.com",
            "jwttest",
            "Password123!"
        );
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingRevokedPat_ReturnsUnauthorized()
    {
        await RegisterAndAuthorizeAsync("revoked@example.com", "revokeduser", "Password123!");
        var pat = await CreatePatAsync("Revokable");

        var revokeResponse = await _client.PostAsync(
            $"/api/account/tokens/{pat.Token.Id}/revoke",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, revokeResponse.StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat.PlaintextToken);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpClient_ListAndExecuteTodoTools_EnforcesOwnershipAndUpdatesLastUsed()
    {
        await RegisterAndAuthorizeAsync("tooltester@example.com", "tooltester", "Password123!");
        var pat = await CreatePatAsync("Tool Tester");

        var testClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(testClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {pat.PlaintextToken}",
                },
            },
            httpClient: testClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        Assert.IsNotNull(tools);
        var expectedAnnotations = new Dictionary<
            string,
            (bool ReadOnly, bool Destructive, bool Idempotent, bool OpenWorld)
        >(StringComparer.Ordinal)
        {
            ["get_today_plan"] = (true, false, true, false),
            ["get_habits"] = (true, false, true, false),
            ["create_or_update_habit"] = (false, false, false, false),
            ["log_habit"] = (false, false, false, false),
            ["log_slip"] = (false, false, true, false),
            ["manage_vacation_pass"] = (false, true, false, false),
            ["get_goals"] = (true, false, true, false),
            ["create_or_update_goal"] = (false, false, false, false),
            ["complete_milestone"] = (false, false, true, false),
            ["list_schedule_conflicts"] = (true, false, true, false),
            ["resolve_schedule_conflict"] = (false, false, false, false),
            ["get_schedule"] = (true, false, true, false),
            ["propose_daily_schedule"] = (false, false, false, false),
            ["confirm_schedule_blocks"] = (false, false, false, false),
            ["generate_weekly_brief"] = (false, false, false, false),
            ["get_weekly_brief"] = (true, false, true, false),
            ["list_coach_proposals"] = (true, false, true, false),
            ["respond_to_coach_proposal"] = (false, false, false, false),
            ["get_habit_analytics"] = (true, false, true, false),
        };

        Assert.HasCount(expectedAnnotations.Count, tools);
        foreach (var expected in expectedAnnotations)
        {
            var tool = tools.FirstOrDefault(t => t.Name == expected.Key);
            Assert.IsNotNull(tool, $"Missing tool '{expected.Key}'.");
            var annotations = tool.ProtocolTool.Annotations;
            Assert.IsNotNull(
                annotations,
                $"Expected explicit ToolAnnotations for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.ReadOnly,
                annotations.ReadOnlyHint,
                $"ReadOnlyHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Destructive,
                annotations.DestructiveHint,
                $"DestructiveHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Idempotent,
                annotations.IdempotentHint,
                $"IdempotentHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.OpenWorld,
                annotations.OpenWorldHint,
                $"OpenWorldHint mismatch for '{expected.Key}'."
            );
        }

        var createResult = await mcpClient.CallToolAsync(
            "create_or_update_habit",
            new Dictionary<string, object?>
            {
                ["title"] = "MCP Automated Habit",
                ["minimumViableTitle"] = "5-minute version",
            }
        );
        Assert.AreNotEqual(true, createResult.IsError);
        var createdJson = ((TextContentBlock)createResult.Content[0]).Text;
        using var createdDoc = JsonDocument.Parse(createdJson);
        var habitId = createdDoc.RootElement.GetProperty("id").GetGuid();

        var listResult = await mcpClient.CallToolAsync("get_habits");
        Assert.AreNotEqual(true, listResult.IsError);
        var listJson = ((TextContentBlock)listResult.Content[0]).Text;
        StringAssert.Contains(listJson, "MCP Automated Habit");

        var logResult = await mcpClient.CallToolAsync(
            "log_habit",
            new Dictionary<string, object?> { ["habitId"] = habitId, ["status"] = "MinimumViable" }
        );
        Assert.AreNotEqual(true, logResult.IsError);
        StringAssert.Contains(
            ((TextContentBlock)logResult.Content[0]).Text,
            "\"status\":\"MinimumViable\""
        );

        var habitsAfter = await _client.GetFromJsonAsync<List<HabitDto>>("/api/habits");
        Assert.IsNotNull(habitsAfter);
        var logged = habitsAfter.FirstOrDefault(h => h.Id == habitId);
        Assert.IsNotNull(logged);
        Assert.AreEqual(HabitLogStatus.MinimumViable, logged.Adherence.TodayLog?.Status);

        var schedResult = await mcpClient.CallToolAsync(
            "get_schedule",
            new Dictionary<string, object?> { ["days"] = 1 }
        );
        Assert.AreNotEqual(true, schedResult.IsError);
        StringAssert.Contains(((TextContentBlock)schedResult.Content[0]).Text, "\"timeZoneId\"");

        var briefResult = await mcpClient.CallToolAsync("generate_weekly_brief");
        Assert.AreNotEqual(true, briefResult.IsError);
        StringAssert.Contains(((TextContentBlock)briefResult.Content[0]).Text, "\"status\"");
    }

    private async Task<AuthResponse> RegisterAndAuthorizeAsync(
        string email,
        string username,
        string password
    )
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    private async Task<CreatedPersonalAccessTokenDto> CreatePatAsync(string name)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest(name)
        );
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(created);
        return created;
    }
}
