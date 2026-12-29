using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class NavigationAndThemeE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ThemeAndAccountSettings_PersistAndLogOutCleanly()
    {
        var (username, _) = await RegisterAndLoginAsync();

        // 1. Open Theme Customizer Dialog and change mode to dark
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Customize Theme" })
            .ClickAsync();

        var themeDialog = Page.Locator("app-theme-customizer-dialog");
        await Expect(themeDialog).ToBeVisibleAsync();
        await themeDialog.Locator("h2").WaitForAsync();
        await themeDialog.Locator("button", new() { HasText = "Dark" }).ClickAsync();
        await themeDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(themeDialog).Not.ToBeVisibleAsync();

        // Reload and verify dark theme persisted
        await Page.ReloadAsync();
        var themeAttr = await Page.Locator("html").GetAttributeAsync("data-theme");
        Assert.AreEqual("dark", themeAttr);

        // 2. Open Account Settings and update username
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        var updatedUsername = $"{username}_v2";
        await accountDialog.Locator("input[formcontrolname='username']").FillAsync(updatedUsername);
        await accountDialog.Locator("button", new() { HasText = "Save Profile" }).ClickAsync();
        await Expect(Page.Locator(".user-name")).ToContainTextAsync(updatedUsername);
        await accountDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        // 3. Check 360px mobile layout has no horizontal overflow
        await Page.SetViewportSizeAsync(360, 640);
        await Expect(Page.Locator("h1")).ToContainTextAsync("Today");
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, "Dashboard overflowed horizontally at 360px width.");
        await Page.SetViewportSizeAsync(1280, 720);

        // 4. Logout
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Log Out" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/login.*"));
        await Expect(Page.Locator("h1")).ToContainTextAsync("Welcome to Coach");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ResponsiveLayoutAndCircularButtons_MobileTabletDesktop_StayInBoundsAndAligned()
    {
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{ServerUrl}/login");
        await Expect(Page.Locator(".auth-card")).ToBeVisibleAsync();

        await AssertNoHorizontalOverflowAsync("login sign-in at 360px");
        await AssertButtonCircularAndCenteredAsync(
            Page.Locator("button.theme-toggle-btn"),
            360,
            "login theme toggle"
        );

        await Page.GetByRole(AriaRole.Tab, new() { Name = "Create Account" }).ClickAsync();
        await Expect(Page.Locator("form[aria-label='Create account form']")).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync("login create-account at 360px");

        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        foreach (var (width, height) in new[] { (360, 800), (768, 1024), (1280, 800) })
        {
            await Page.SetViewportSizeAsync(width, height);
            await Page.WaitForTimeoutAsync(150);
            await Expect(Page.Locator("h1")).ToContainTextAsync("Today");
            await AssertNoHorizontalOverflowAsync($"dashboard at {width}x{height}");
            await AssertVisibleIconButtonsCircularAsync(
                Page.Locator(".top-actions button[mat-icon-button]"),
                width,
                $"navbar at {width}x{height}"
            );
        }

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);

        // Verify circular global search button opens Spotlight dialog cleanly at 360px
        var searchBtn = Page.GetByTestId("global-search-btn");
        await AssertButtonCircularAndCenteredAsync(searchBtn, 360, "mobile search button");
        await searchBtn.ClickAsync();
        var searchDialog = Page.GetByTestId("global-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();
        var searchBox = await searchDialog.BoundingBoxAsync();
        Assert.IsNotNull(searchBox);
        Assert.IsTrue(
            searchBox.X >= -0.5f && searchBox.X + searchBox.Width <= 360.5f,
            $"Global search dialog overflowed 360px viewport ({searchBox.X}..{searchBox.X + searchBox.Width})."
        );
        await Page.Keyboard.PressAsync("Escape");
        await Expect(searchDialog).Not.ToBeVisibleAsync();

        await Page.Locator("nav.mobile-bottom-nav a[routerlink='/goals']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals");
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await Expect(habitDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(habitDialog, 360, "habit dialog");
        await CaptureVisualQaAsync("04b-habit-dialog-mobile-360", fullPage: false);
        await habitDialog.Locator("button.close-btn").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();
        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(accountDialog, 360, "account dialog");
        await accountDialog.Locator("button.close-btn").ClickAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Customize Theme" })
            .ClickAsync();
        var themeDialog = Page.Locator("app-theme-customizer-dialog");
        await Expect(themeDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(themeDialog, 360, "theme dialog");
        await themeDialog.Locator("button.close-btn").ClickAsync();
        await Expect(themeDialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task GlobalSearchDialog_CtrlKToggleAndHabitSearch_WorksEndToEnd()
    {
        await RegisterAndLoginAsync();

        // Create a habit via Goals workspace so search finds it
        var habitTitle = $"Searchable Habit {Guid.NewGuid():N}"[..24];
        await CreateHabitViaGoalsAsync(habitTitle);

        // Toggle open via Ctrl+K, search for habit, verify quick actions filter out
        await Page.Locator("main h1").First.ClickAsync();
        await Page.Keyboard.PressAsync("Control+k");
        var searchDialog = Page.GetByTestId("global-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();
        await Expect(searchDialog.GetByTestId("global-search-quick-action").First)
            .ToBeVisibleAsync();

        await searchDialog.GetByTestId("global-search-input").FillAsync(habitTitle);
        var hit = searchDialog.GetByTestId("global-search-hit");
        await Expect(hit).ToHaveCountAsync(1);
        await Expect(hit.First).ToContainTextAsync(habitTitle);
        await Expect(searchDialog.GetByTestId("global-search-quick-action")).ToHaveCountAsync(0);

        // Ctrl+K while already open toggles it closed cleanly
        await Page.Keyboard.PressAsync("Control+k");
        await Expect(searchDialog).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MobileBottomNav_StaysPinnedToViewportBottomAcrossScrollDialogInputCloseAndKeyboardShrink()
    {
        await Page.SetViewportSizeAsync(390, 844);
        await RegisterAndLoginAsync();

        await Page.Locator("nav.mobile-bottom-nav a[routerlink='/schedule']").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/schedule.*"));
        await Expect(Page.Locator("h1")).ToContainTextAsync("Schedule");

        var mobileNav = Page.Locator("nav.mobile-bottom-nav");
        var topBar = Page.Locator("mat-toolbar.top-bar");
        await Expect(mobileNav).ToBeVisibleAsync();
        await Expect(topBar).ToBeVisibleAsync();

        // Scroll page vertically (if scrollable) and verify bottom nav stays flush at bottom and top bar at top
        await Page.EvaluateAsync("() => window.scrollTo(0, 400)");
        await Page.WaitForTimeoutAsync(100);
        var navBoxAfterScroll = await mobileNav.BoundingBoxAsync();
        var topBoxAfterScroll = await topBar.BoundingBoxAsync();
        Assert.IsNotNull(navBoxAfterScroll);
        Assert.IsNotNull(topBoxAfterScroll);
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(navBoxAfterScroll.Y + navBoxAfterScroll.Height - 844f),
            $"Mobile bottom nav drifted from viewport bottom after scroll (bottom={navBoxAfterScroll.Y + navBoxAfterScroll.Height})."
        );
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(topBoxAfterScroll.Y),
            $"Top bar drifted from viewport top after scroll (top={topBoxAfterScroll.Y})."
        );

        // Open Global Search dialog, focus and type in its input, then close while input is focused
        await Page.GetByTestId("global-search-btn").ClickAsync();
        var searchDialog = Page.GetByTestId("global-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();
        var searchInput = searchDialog.GetByTestId("global-search-input");
        await searchInput.FocusAsync();
        await searchInput.FillAsync("Morning");
        await Expect(searchInput).ToBeFocusedAsync();

        await Page.Keyboard.PressAsync("Escape");
        await Expect(searchDialog).Not.ToBeVisibleAsync();
        // Wait past PwaService viewport stabilization timers (80/260/420ms) so later assertions don't race them
        await Page.WaitForTimeoutAsync(520);

        var postDialogState = await Page.EvaluateAsync<string>(
            @"() => {
                const activeTag = document.activeElement?.tagName ?? '';
                const hasScrollBlock = document.documentElement.classList.contains('cdk-global-scrollblock');
                return `${activeTag}|${hasScrollBlock}`;
            }"
        );
        var stateParts = postDialogState.Split('|');
        Assert.AreNotEqual(
            "INPUT",
            stateParts[0],
            "Search input should blur cleanly when closing the dialog."
        );
        Assert.AreEqual(
            "false",
            stateParts[1],
            "cdk-global-scrollblock should be removed after closing dialog."
        );

        var navBoxAfterDialog = await mobileNav.BoundingBoxAsync();
        var topBoxAfterDialog = await topBar.BoundingBoxAsync();
        Assert.IsNotNull(navBoxAfterDialog);
        Assert.IsNotNull(topBoxAfterDialog);
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(navBoxAfterDialog.Y + navBoxAfterDialog.Height - 844f),
            $"Mobile bottom nav stuck off bottom after closing dialog with focused input (bottom={navBoxAfterDialog.Y + navBoxAfterDialog.Height})."
        );
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(topBoxAfterDialog.Y),
            $"Top bar shifted after closing dialog with focused input (top={topBoxAfterDialog.Y})."
        );

        // Verify virtual keyboard class hides mobile bottom nav while typing and restores cleanly
        await Page.EvaluateAsync(
            "() => document.documentElement.classList.add('app-virtual-keyboard-open')"
        );
        await Expect(mobileNav).Not.ToBeVisibleAsync();
        await Page.EvaluateAsync(
            "() => document.documentElement.classList.remove('app-virtual-keyboard-open')"
        );
        await Expect(mobileNav).ToBeVisibleAsync();
        var navBoxAfterKeyboard = await mobileNav.BoundingBoxAsync();
        Assert.IsNotNull(navBoxAfterKeyboard);
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(navBoxAfterKeyboard.Y + navBoxAfterKeyboard.Height - 844f),
            $"Mobile bottom nav did not restore to bottom after keyboard class removal (bottom={navBoxAfterKeyboard.Y + navBoxAfterKeyboard.Height})."
        );

        // Verify data-vv-offset fallback shifts mobile bottom nav by --app-vv-bottom-offset
        await Page.EvaluateAsync(
            @"() => {
                document.documentElement.setAttribute('data-vv-offset', 'true');
                document.documentElement.style.setProperty('--app-vv-bottom-offset', '320px');
            }"
        );
        var shiftedNavTop = await mobileNav.EvaluateAsync<double>(
            "el => el.getBoundingClientRect().top"
        );
        Assert.IsLessThanOrEqualTo(
            1.5,
            Math.Abs(shiftedNavTop - (navBoxAfterKeyboard.Y + 320)),
            $"Expected data-vv-offset to shift bottom nav down by 320px (got {shiftedNavTop}, base {navBoxAfterKeyboard.Y})."
        );
        await Page.EvaluateAsync(
            @"() => {
                document.documentElement.removeAttribute('data-vv-offset');
                document.documentElement.style.removeProperty('--app-vv-bottom-offset');
            }"
        );
    }

    private async Task AssertNoHorizontalOverflowAsync(string context)
    {
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, $"Horizontal overflow detected on {context}.");
    }

    private async Task AssertVisibleIconButtonsCircularAsync(
        ILocator buttons,
        int viewportWidth,
        string context
    )
    {
        var count = await buttons.CountAsync();
        for (var i = 0; i < count; i++)
        {
            var btn = buttons.Nth(i);
            if (await btn.IsVisibleAsync())
            {
                await AssertButtonCircularAndCenteredAsync(btn, viewportWidth, $"{context} #{i}");
            }
        }
    }

    private async Task AssertButtonCircularAndCenteredAsync(
        ILocator button,
        int viewportWidth,
        string label
    )
    {
        await Expect(button).ToBeVisibleAsync();
        var box = await button.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing bounding box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} clipped horizontally ({box.X}..{box.X + box.Width}) for viewport {viewportWidth}."
        );
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(box.Width - box.Height),
            $"{label} must be circular (got {box.Width}x{box.Height})."
        );

        var iconOffset = await button.EvaluateAsync<double[]?>(
            @"btn => {
                const icon = btn.querySelector('mat-icon');
                if (!icon) return null;
                const b = btn.getBoundingClientRect();
                const i = icon.getBoundingClientRect();
                if (i.width <= 0 || i.height <= 0) return null;
                return [
                    Math.abs((i.left + i.width / 2) - (b.left + b.width / 2)),
                    Math.abs((i.top + i.height / 2) - (b.top + b.height / 2))
                ];
            }"
        );
        if (iconOffset is not null)
        {
            Assert.IsTrue(
                iconOffset[0] <= 2.5 && iconOffset[1] <= 2.5,
                $"{label} icon should be centered (dx={iconOffset[0]:F2}, dy={iconOffset[1]:F2})."
            );
        }
    }

    private async Task AssertDialogMobileHeaderAndBoundsAsync(
        ILocator dialogRoot,
        int viewportWidth,
        string label
    )
    {
        await Page.WaitForTimeoutAsync(200);
        var box = await dialogRoot.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing dialog box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} overflows mobile viewport ({box.X}..{box.X + box.Width})."
        );

        var badge = dialogRoot.Locator(".header-icon-badge, .dialog-icon-badge").First;
        var title = dialogRoot.Locator("h2").First;
        var badgeBox = await badge.BoundingBoxAsync();
        var titleBox = await title.BoundingBoxAsync();
        Assert.IsNotNull(badgeBox, $"Missing badge box for {label}.");
        Assert.IsNotNull(titleBox, $"Missing title box for {label}.");
        Assert.IsLessThanOrEqualTo(
            titleBox.X + 4,
            badgeBox.X + badgeBox.Width,
            $"{label} badge and title must sit side by side cleanly (badge right={badgeBox.X + badgeBox.Width}, title left={titleBox.X})."
        );

        var closeBtn = dialogRoot.Locator("button.close-btn").First;
        await AssertButtonCircularAndCenteredAsync(
            closeBtn,
            viewportWidth,
            $"{label} close button"
        );
    }
}
