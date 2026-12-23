using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class AuthSessionResilienceE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task PersistentSession_HasNoExpClaim_AndSurvivesApiOutageAcrossReloadAndRecovery()
    {
        var (username, _) = await RegisterAndLoginAsync();
        await Expect(Page.Locator(".user-name")).ToContainTextAsync(username);

        var storageSnapshot = await Page.EvaluateAsync<string>(
            """
            () => {
                const token = localStorage.getItem('coach-token');
                const userRaw = localStorage.getItem('coach-user');
                let hasExp = null;
                if (token && token.split('.').length === 3) {
                    const b64 = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
                    const payload = JSON.parse(atob(b64.padEnd(b64.length + ((4 - (b64.length % 4)) % 4), '=')));
                    hasExp = Object.prototype.hasOwnProperty.call(payload, 'exp');
                }
                return JSON.stringify({
                    hasToken: Boolean(token),
                    hasExp,
                    user: userRaw ? JSON.parse(userRaw) : null,
                });
            }
            """
        );
        using (var doc = JsonDocument.Parse(storageSnapshot))
        {
            Assert.IsTrue(doc.RootElement.GetProperty("hasToken").GetBoolean());
            Assert.IsFalse(
                doc.RootElement.GetProperty("hasExp").GetBoolean(),
                "Default session JWT should omit the exp claim so logins remain persistent."
            );
            Assert.AreEqual(
                username,
                doc.RootElement.GetProperty("user").GetProperty("username").GetString()
            );
        }

        // Create a habit to verify data reloads once API recovers
        var habitTitle = $"Resilient Habit {Guid.NewGuid():N}"[..23];
        await Page.GetByTestId("new-habit-btn").ClickAsync();
        var dialog = Page.Locator("app-habit-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await dialog.Locator("input[formcontrolname='title']").FillAsync(habitTitle);
        await dialog.Locator("button[type='submit']").ClickAsync();
        await Expect(Page.Locator("app-habit-check-in-card", new() { HasText = habitTitle }))
            .ToBeVisibleAsync();

        var apiOffline = true;
        await Context.RouteAsync(
            "**/api/**",
            async route =>
            {
                if (apiOffline)
                {
                    await route.FulfillAsync(
                        new RouteFulfillOptions
                        {
                            Status = 502,
                            ContentType = "text/plain",
                            Body = "Bad Gateway",
                        }
                    );
                    return;
                }

                await route.ContinueAsync();
            }
        );

        await Page.ReloadAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/today.*"));
        await Expect(Page.Locator(".user-name")).ToContainTextAsync(username);

        var banner = Page.GetByTestId("connection-banner");
        await Expect(banner).ToBeVisibleAsync();
        await Expect(banner).ToContainTextAsync("still signed in");

        await Page.SetViewportSizeAsync(360, 640);
        await Expect(banner).ToBeVisibleAsync();
        var hasHorizontalOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            hasHorizontalOverflow,
            "Connection banner should not cause horizontal overflow at 360px mobile width."
        );
        await Page.SetViewportSizeAsync(1280, 720);

        var tokenDuringOutage = await Page.EvaluateAsync<string?>(
            "() => localStorage.getItem('coach-token')"
        );
        Assert.IsFalse(string.IsNullOrWhiteSpace(tokenDuringOutage));

        apiOffline = false;
        await Expect(banner).Not.ToBeVisibleAsync(new() { Timeout = 10000 });
        await Expect(Page).ToHaveURLAsync(new Regex(".*/today.*"));
        await Expect(Page.Locator("body"))
            .ToContainTextAsync(habitTitle, new() { Timeout = 10000 });
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task InvalidSession_Receiving401OnStartup_ClearsStorageAndRedirectsToLogin()
    {
        await RegisterAndLoginAsync();

        await Page.EvaluateAsync("() => localStorage.setItem('coach-token', 'tampered.jwt.token')");
        await Page.ReloadAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/login.*"), new() { Timeout = 10000 });

        var remainingToken = await Page.EvaluateAsync<string?>(
            "() => localStorage.getItem('coach-token')"
        );
        var remainingUser = await Page.EvaluateAsync<string?>(
            "() => localStorage.getItem('coach-user')"
        );
        Assert.IsNull(remainingToken);
        Assert.IsNull(remainingUser);
    }
}
