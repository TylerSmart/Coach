using Microsoft.Playwright;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.Client.E2ETests;

[TestClass]
public sealed class McpAndPatE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task PersonalAccessToken_MintInUI_ExecuteMcpTools_VerifyLastUsed()
    {
        await RegisterAndLoginAsync();

        await Page.Locator(".user-profile-btn").ClickAsync();
        var tokensMenuItem = Page.Locator(
            "button[mat-menu-item]",
            new() { HasText = "MCP & API Tokens" }
        );
        await Expect(tokensMenuItem).ToBeVisibleAsync();
        await tokensMenuItem.ClickAsync();

        var dialog = Page.Locator("app-account-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        var activeTab = dialog.Locator(".mat-mdc-tab[aria-selected='true']");
        await Expect(activeTab).ToContainTextAsync("MCP Tokens");
        await Expect(dialog.Locator(".mcp-config-card")).ToBeVisibleAsync();

        await dialog.Locator("input[formcontrolname='name']").FillAsync("E2E MCP Client");
        await dialog.Locator("mat-select[formcontrolname='expirationDays']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "30 days" }).ClickAsync();
        await dialog.Locator("button.generate-btn").ClickAsync();

        var secretCode = dialog.Locator(".pat-secret-value");
        await Expect(secretCode).ToBeVisibleAsync();
        var plaintextToken = (await secretCode.InnerTextAsync()).Trim();
        Assert.StartsWith("pat_", plaintextToken);

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(new Uri(ServerUrl), "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {plaintextToken}",
                },
            },
            httpClient: httpClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        var toolNames = tools.Select(t => t.Name).ToHashSet();
        Assert.Contains("get_today_plan", toolNames);
        Assert.Contains("get_habits", toolNames);
        Assert.Contains("create_or_update_habit", toolNames);
        Assert.Contains("log_habit", toolNames);
        Assert.Contains("log_slip", toolNames);
        Assert.Contains("manage_vacation_pass", toolNames);
        Assert.Contains("get_goals", toolNames);
        Assert.Contains("create_or_update_goal", toolNames);
        Assert.Contains("complete_milestone", toolNames);
        Assert.DoesNotContain("record_daily_checkin", toolNames);

        var habitTitle = $"MCP Habit {Guid.NewGuid():N}"[..20];
        var createResult = await mcpClient.CallToolAsync(
            "create_or_update_habit",
            new Dictionary<string, object?> { ["title"] = habitTitle, ["kind"] = "Build" }
        );
        Assert.AreNotEqual(true, createResult.IsError);
        StringAssert.Contains(((TextContentBlock)createResult.Content[0]).Text, habitTitle);

        var todayResult = await mcpClient.CallToolAsync(
            "get_today_plan",
            new Dictionary<string, object?>()
        );
        Assert.AreNotEqual(true, todayResult.IsError);
        StringAssert.Contains(((TextContentBlock)todayResult.Content[0]).Text, habitTitle);

        // Close and re-open dialog to verify Last used is populated
        await dialog.Locator("button[aria-label='Close account settings']").ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);

        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "MCP & API Tokens" })
            .ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator(".token-item", new() { HasText = "E2E MCP Client" }))
            .Not.ToContainTextAsync("Never used");
    }
}
