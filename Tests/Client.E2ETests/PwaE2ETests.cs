using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class PwaE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task PwaManifestAndServiceWorkerAssets_ServeWithExpectedMimeTypesAndHeaders()
    {
        await Page.GotoAsync($"{ServerUrl}/login");

        var manifestHref = await Page.Locator("link[rel='manifest']").GetAttributeAsync("href");
        Assert.AreEqual("site.webmanifest", manifestHref);
        Assert.AreEqual(
            "yes",
            await Page.Locator("meta[name='apple-mobile-web-app-capable']")
                .GetAttributeAsync("content")
        );
        Assert.AreEqual(
            "Coach",
            await Page.Locator("meta[name='apple-mobile-web-app-title']")
                .GetAttributeAsync("content")
        );

        var viewportContent = await Page.Locator("meta[name='viewport']")
            .GetAttributeAsync("content");
        Assert.IsNotNull(viewportContent);
        StringAssert.Contains(viewportContent, "maximum-scale=1");
        StringAssert.Contains(viewportContent, "user-scalable=no");
        StringAssert.Contains(viewportContent, "viewport-fit=cover");

        var rootStyles = await Page.EvaluateAsync<string[]>(
            """
            () => {
                const htmlStyle = getComputedStyle(document.documentElement);
                const bodyStyle = getComputedStyle(document.body);
                return [
                    htmlStyle.overscrollBehaviorY,
                    bodyStyle.overscrollBehaviorY,
                    htmlStyle.touchAction,
                    bodyStyle.touchAction,
                ];
            }
            """
        );
        Assert.AreEqual("none", rootStyles[0]);
        Assert.AreEqual("none", rootStyles[1]);
        StringAssert.Contains(rootStyles[2], "pan-x");
        StringAssert.Contains(rootStyles[2], "pan-y");
        Assert.DoesNotContain("pinch-zoom", rootStyles[2]);
        StringAssert.Contains(rootStyles[3], "pan-x");
        StringAssert.Contains(rootStyles[3], "pan-y");
        Assert.DoesNotContain("pinch-zoom", rootStyles[3]);

        var manifestResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/site.webmanifest");
        Assert.AreEqual(200, manifestResponse.Status);
        StringAssert.Contains(
            manifestResponse.Headers["content-type"],
            "application/manifest+json"
        );
        AssertNoCache(manifestResponse, "/site.webmanifest");

        using var manifestDoc = JsonDocument.Parse(await manifestResponse.TextAsync());
        var root = manifestDoc.RootElement;
        Assert.AreEqual("/", root.GetProperty("id").GetString());
        Assert.AreEqual("Coach", root.GetProperty("name").GetString());
        Assert.AreEqual("standalone", root.GetProperty("display").GetString());

        var icons = root.GetProperty("icons").EnumerateArray().ToList();
        var purposes = icons.Select(i => i.GetProperty("purpose").GetString()).ToHashSet();
        Assert.Contains("any", purposes, "Manifest must declare 'any' icons.");
        Assert.Contains("maskable", purposes, "Manifest must declare dedicated 'maskable' icons.");
        Assert.Contains("monochrome", purposes, "Manifest must declare 'monochrome' icons.");

        foreach (var icon in icons)
        {
            var src = icon.GetProperty("src").GetString()!;
            var iconResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/{src.TrimStart('/')}");
            Assert.AreEqual(200, iconResponse.Status, $"Icon '{src}' failed to load.");
            var bytes = await iconResponse.BodyAsync();
            Assert.IsGreaterThan(0, bytes.Length, $"Icon '{src}' was empty.");
        }

        foreach (var swPath in new[] { "/ngsw.json", "/ngsw-worker.js", "/index.html" })
        {
            var swResp = await Page.APIRequest.GetAsync($"{ServerUrl}{swPath}");
            Assert.AreEqual(200, swResp.Status, $"Expected 200 for {swPath}");
            AssertNoCache(swResp, swPath);
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ServiceWorker_RegistersAndServesCachedDashboardOfflineWithoutSigningOut()
    {
        var (username, _) = await RegisterAndLoginAsync();

        var isControlled = await Page.EvaluateAsync<bool>(
            """
            async () => {
                if (!('serviceWorker' in navigator)) return false;
                if (navigator.serviceWorker.controller) return true;
                await navigator.serviceWorker.ready;
                return Boolean(navigator.serviceWorker.controller);
            }
            """
        );
        if (!isControlled)
        {
            await Page.ReloadAsync();
            await Page.EvaluateAsync("() => navigator.serviceWorker.ready");
        }

        var habitTitle = $"Offline Habit {Guid.NewGuid():N}"[..21];
        await CreateHabitViaGoalsAsync(habitTitle);
        await Expect(Page.Locator("app-habit-check-in-card", new() { HasText = habitTitle }))
            .ToBeVisibleAsync();

        await Context.SetOfflineAsync(true);
        try
        {
            await Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });

            await Expect(Page).ToHaveURLAsync(new Regex(".*/today.*"));
            await Expect(Page.Locator("h1")).ToContainTextAsync("Today", new() { Timeout = 15000 });
            await Expect(Page.Locator("body")).ToContainTextAsync(habitTitle);
            await Expect(Page.Locator(".user-name")).ToContainTextAsync(username);

            var banner = Page.GetByTestId("connection-banner");
            await Expect(banner).ToBeVisibleAsync(new() { Timeout = 15000 });
        }
        finally
        {
            await Context.SetOfflineAsync(false);
        }

        await Expect(Page.GetByTestId("connection-banner"))
            .Not.ToBeVisibleAsync(new() { Timeout = 15000 });
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ManualUpdateCheck_ShowsOnlyWhenInstalled_ChecksServiceWorkerAndShowsStatus()
    {
        await RegisterAndLoginAsync();
        await WaitForServiceWorkerControlAsync();

        var userMenuBtn = Page.Locator("button.user-profile-btn");
        await userMenuBtn.ClickAsync();
        await Expect(Page.GetByTestId("pwa-check-update-menu-item")).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);

        await Page.EvaluateAsync("() => window.dispatchEvent(new Event('appinstalled'))");

        await userMenuBtn.ClickAsync();
        var checkUpdateBtn = Page.GetByTestId("pwa-check-update-menu-item");
        await Expect(checkUpdateBtn).ToBeVisibleAsync();
        await Expect(checkUpdateBtn).ToContainTextAsync("Check for Updates");
        await checkUpdateBtn.ClickAsync();

        var snackbar = Page.Locator("mat-snack-bar-container")
            .Filter(new() { HasText = "Coach is up to date." });
        await Expect(snackbar).ToBeVisibleAsync(new() { Timeout = 15000 });

        await Page.SetViewportSizeAsync(360, 640);
        await userMenuBtn.ClickAsync();
        await Expect(checkUpdateBtn).ToBeVisibleAsync();
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, "User menu overflowed at 360px mobile viewport.");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);
        await Page.SetViewportSizeAsync(1280, 720);
    }

    private async Task WaitForServiceWorkerControlAsync()
    {
        var controlled = await Page.EvaluateAsync<bool>(
            """
            async () => {
                if (!('serviceWorker' in navigator)) return false;
                await navigator.serviceWorker.ready;
                if (navigator.serviceWorker.controller) return true;
                return await new Promise((resolve) => {
                    const timeout = setTimeout(() => resolve(Boolean(navigator.serviceWorker.controller)), 10000);
                    navigator.serviceWorker.addEventListener('controllerchange', () => {
                        clearTimeout(timeout);
                        resolve(true);
                    }, { once: true });
                });
            }
            """
        );

        if (!controlled)
        {
            await Page.ReloadAsync();
            controlled = await Page.EvaluateAsync<bool>(
                "async () => { await navigator.serviceWorker.ready; return Boolean(navigator.serviceWorker.controller); }"
            );
        }

        Assert.IsTrue(
            controlled,
            "Expected Angular Service Worker (ngsw-worker.js) to control the page."
        );
    }

    private static void AssertNoCache(IAPIResponse response, string path)
    {
        Assert.IsTrue(
            response.Headers.TryGetValue("cache-control", out var cacheControl),
            $"Expected Cache-Control header for {path}"
        );
        StringAssert.Contains(cacheControl.ToLowerInvariant(), "no-cache");
        StringAssert.Contains(cacheControl.ToLowerInvariant(), "must-revalidate");
    }
}
