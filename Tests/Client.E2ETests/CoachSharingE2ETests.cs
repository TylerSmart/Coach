using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class CoachSharingE2ETests : E2ETestBase
{
    private async Task RegisterAndLoginOnPageAsync(
        IPage page,
        string serverUrl,
        string username,
        string email,
        string password = "AppSecret123!"
    )
    {
        await page.GotoAsync($"{serverUrl}/login");
        await page.Locator(".mat-mdc-tab", new() { HasText = "Create Account" }).ClickAsync();

        var registerForm = page.Locator("form[aria-label='Create account form']");
        await registerForm.Locator("input[formcontrolname='username']").FillAsync(username);
        await registerForm.Locator("input[formcontrolname='email']").FillAsync(email);
        await registerForm.Locator("input[formcontrolname='password']").FillAsync(password);
        await registerForm.Locator("input[formcontrolname='confirmPassword']").FillAsync(password);

        await registerForm.Locator("button[type='submit']").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex(".*/today.*"), new() { Timeout = 15000 });
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task SharedGoalsAndHabits_CollaboratorAndViewerMultiUserFlow_WorksEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var ownerUser = $"own_{suffix}";
        var collabUser = $"col_{suffix}";
        var viewerUser = $"vwr_{suffix}";

        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginOnPageAsync(Page, ServerUrl, ownerUser, $"{ownerUser}@example.com");

        var (_, collabPage) = await CreateIsolatedPageAsync("collaborator");
        await RegisterAndLoginOnPageAsync(
            collabPage,
            ServerUrl,
            collabUser,
            $"{collabUser}@example.com"
        );

        var (_, viewerPage) = await CreateIsolatedPageAsync("viewer");
        await RegisterAndLoginOnPageAsync(
            viewerPage,
            ServerUrl,
            viewerUser,
            $"{viewerUser}@example.com"
        );

        // 1. Owner creates a Goal with Milestone and a SharedCompletion Habit
        await Page.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals, Habits & Routines");

        await Page.GetByTestId("create-goal-btn").ClickAsync();
        var goalDialog = Page.Locator("app-goal-dialog");
        await goalDialog.Locator("input[formcontrolname='title']").FillAsync("Team Fitness Push");
        await goalDialog.GetByTestId("goal-submit-btn").ClickAsync();
        await Expect(goalDialog).Not.ToBeVisibleAsync();

        var goalCard = Page.Locator("mat-card.goal-card", new() { HasText = "Team Fitness Push" });
        await Expect(goalCard).ToBeVisibleAsync();

        await goalCard.Locator("button", new() { HasText = "Milestone" }).ClickAsync();
        var msDialog = Page.Locator("app-milestone-dialog");
        await msDialog.Locator("input[formcontrolname='title']").FillAsync("First group 5K");
        await msDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(msDialog).Not.ToBeVisibleAsync();
        await Expect(goalCard).ToContainTextAsync("First group 5K");

        // Owner creates a SharedCompletion Habit
        await Page.GetByTestId("create-habit-btn").ClickAsync();
        var habitDialog = Page.Locator("app-habit-dialog");
        await habitDialog
            .Locator("input[formcontrolname='title']")
            .FillAsync("Shared Evening Walk");
        await habitDialog.Locator(".mat-step-header", new() { HasText = "Schedule" }).ClickAsync();
        await habitDialog.GetByTestId("habit-sharing-mode-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Shared completion" }).ClickAsync();
        await habitDialog.GetByTestId("habit-submit-btn").ClickAsync();
        await Expect(habitDialog).Not.ToBeVisibleAsync();

        // Share Goal with Collaborator and Viewer
        await goalCard.Locator("button[aria-label='Share goal']").ClickAsync();
        var shareDialog = Page.Locator("app-share-item-dialog");
        await Expect(shareDialog).ToBeVisibleAsync();
        await shareDialog.GetByTestId("share-identifier-input").FillAsync(collabUser);
        await shareDialog.GetByTestId("share-invite-submit-btn").ClickAsync();
        await Expect(shareDialog).ToContainTextAsync(collabUser);

        await shareDialog.GetByTestId("share-identifier-input").FillAsync(viewerUser);
        await shareDialog.GetByTestId("share-role-select").ClickAsync();
        var viewerOpt1 = Page.Locator("mat-option", new() { HasText = "Viewer" }).First;
        await Expect(viewerOpt1).ToBeVisibleAsync();
        await viewerOpt1.ClickAsync();
        await shareDialog.GetByTestId("share-invite-submit-btn").ClickAsync();
        await Expect(shareDialog).ToContainTextAsync(viewerUser);
        await shareDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(shareDialog).Not.ToBeVisibleAsync();

        // Share Habit with Collaborator and Viewer (using prior collaborator quick-pick chip!)
        await Page.Locator(".mat-mdc-tab", new() { HasText = "Habits" }).ClickAsync();
        var habitCard = Page.Locator(
            "mat-card.item-card",
            new() { HasText = "Shared Evening Walk" }
        );
        await Expect(habitCard).ToBeVisibleAsync();
        await habitCard.Locator("button[aria-label='Share habit']").ClickAsync();
        await Expect(shareDialog).ToBeVisibleAsync();

        var collabChip = shareDialog
            .GetByTestId("collaborator-suggestion-chip")
            .Filter(new() { HasText = collabUser });
        await Expect(collabChip).ToBeVisibleAsync();
        await collabChip.ClickAsync();
        await shareDialog.GetByTestId("share-invite-submit-btn").ClickAsync();
        await Expect(shareDialog).ToContainTextAsync(collabUser);
        await Expect(shareDialog.GetByTestId("share-identifier-input")).ToHaveValueAsync("");

        await shareDialog.GetByTestId("share-identifier-input").FillAsync(viewerUser);
        await shareDialog.GetByTestId("share-role-select").ClickAsync();
        var viewerOpt2 = Page.Locator("mat-option", new() { HasText = "Viewer" }).First;
        await Expect(viewerOpt2).ToBeVisibleAsync();
        await viewerOpt2.ClickAsync();
        await shareDialog.GetByTestId("share-invite-submit-btn").ClickAsync();
        await Expect(shareDialog).ToContainTextAsync(viewerUser);
        await shareDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();

        // 2. Collaborator accepts invites directly inside Notification Bell
        await collabPage.GetByTestId("notification-bell-btn").ClickAsync();
        var collabInvites = collabPage.GetByTestId("notif-pending-invitations");
        await Expect(collabInvites).ToBeVisibleAsync();
        await collabInvites.GetByTestId("notif-accept-invite-btn").First.ClickAsync();
        await collabPage.WaitForTimeoutAsync(400);
        if (await collabInvites.GetByTestId("notif-accept-invite-btn").CountAsync() > 0)
        {
            await collabInvites.GetByTestId("notif-accept-invite-btn").First.ClickAsync();
            await collabPage.WaitForTimeoutAsync(400);
        }
        await collabPage.Keyboard.PressAsync("Escape");

        // Collaborator logs SharedCompletion habit on Today Hub
        await collabPage.GotoAsync($"{ServerUrl}/today");
        var collabTodayCard = collabPage.Locator(
            "app-habit-check-in-card",
            new() { HasText = "Shared Evening Walk" }
        );
        await Expect(collabTodayCard).ToBeVisibleAsync();
        await collabTodayCard.Locator("button.action-full").ClickAsync();
        await Expect(collabTodayCard).ToContainTextAsync($"by {collabUser}");

        // Collaborator completes milestone on Goals page
        await collabPage.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        var collabGoalCard = collabPage.Locator(
            "mat-card.goal-card",
            new() { HasText = "Team Fitness Push" }
        );
        await Expect(collabGoalCard).ToBeVisibleAsync();
        await collabGoalCard.Locator("mat-checkbox").First.ClickAsync();
        await Expect(collabGoalCard).ToContainTextAsync("1/1");

        // 3. Viewer accepts invites from Goals page banner and sees read-only views
        await viewerPage.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        var viewerPendingPanel = viewerPage.GetByTestId("pending-invitations-panel");
        await Expect(viewerPendingPanel).ToBeVisibleAsync();
        await viewerPendingPanel.GetByTestId("accept-invite-btn").First.ClickAsync();
        await viewerPage.WaitForTimeoutAsync(400);
        if (await viewerPendingPanel.GetByTestId("accept-invite-btn").CountAsync() > 0)
        {
            await viewerPendingPanel.GetByTestId("accept-invite-btn").First.ClickAsync();
            await viewerPage.WaitForTimeoutAsync(400);
        }

        var viewerGoalCard = viewerPage.Locator(
            "mat-card.goal-card",
            new() { HasText = "Team Fitness Push" }
        );
        await Expect(viewerGoalCard).ToBeVisibleAsync();
        await Expect(viewerGoalCard).ToContainTextAsync($"Following · {ownerUser}");
        await Expect(viewerGoalCard.Locator("button[aria-label='Edit goal']")).ToHaveCountAsync(0);
        await Expect(viewerGoalCard.Locator("button[aria-label='Delete goal']"))
            .ToHaveCountAsync(0);

        // Viewer sees read-only Following section on Today Hub
        await viewerPage.GotoAsync($"{ServerUrl}/today");
        var followingSection = viewerPage.GetByTestId("today-following-section");
        await Expect(followingSection).ToBeVisibleAsync();
        await Expect(followingSection).ToContainTextAsync("Shared Evening Walk");
        await Expect(followingSection).ToContainTextAsync("Read-only accountability view");
        await Expect(followingSection.Locator("button.action-full")).ToHaveCountAsync(0);

        // Owner sees collaborator's shared completion + completed milestone
        await Page.GotoAsync($"{ServerUrl}/today");
        var ownerTodayCard = Page.Locator(
            "app-habit-check-in-card",
            new() { HasText = "Shared Evening Walk" }
        );
        await Expect(ownerTodayCard).ToBeVisibleAsync();
        await Expect(ownerTodayCard).ToContainTextAsync($"by {collabUser}");

        // Viewer leaves goal cleanly via Share dialog
        await viewerPage.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        await viewerGoalCard.Locator("button[aria-label='Share goal']").ClickAsync();
        var viewerShareDialog = viewerPage.Locator("app-share-item-dialog");
        await Expect(viewerShareDialog).ToBeVisibleAsync();
        await viewerShareDialog.GetByTestId("leave-shared-item-btn").ClickAsync();
        await Expect(viewerShareDialog).Not.ToBeVisibleAsync();
        await Expect(viewerGoalCard).ToHaveCountAsync(0);

        // Verify 360px mobile viewport layout without horizontal overflow
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{ServerUrl}/goals");
        await Expect(Page.Locator("h1")).ToContainTextAsync("Goals, Habits & Routines");
        var overflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(overflow, "Goals workspace overflowed horizontally at 360px.");

        await Page.Locator("mat-card.goal-card", new() { HasText = "Team Fitness Push" })
            .Locator("button[aria-label='Share goal']")
            .ClickAsync();
        await Expect(Page.Locator("app-share-item-dialog")).ToBeVisibleAsync();
        var dialogOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(dialogOverflow, "Share dialog overflowed horizontally at 360px.");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ShareDialog_LiveUserSearch_PopulatesMatchesAndInvitesSelectedUser()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var ownerUser = $"srch_own_{suffix}";
        var targetUser = $"srch_tgt_{suffix}";
        var targetEmail = $"find_{suffix}@example.com";

        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginOnPageAsync(Page, ServerUrl, ownerUser, $"{ownerUser}@example.com");

        var (_, targetPage) = await CreateIsolatedPageAsync("target");
        await RegisterAndLoginOnPageAsync(targetPage, ServerUrl, targetUser, targetEmail);

        await Page.Locator("nav.desktop-nav a[routerlink='/goals']").ClickAsync();
        await Page.GetByTestId("create-goal-btn").ClickAsync();
        var goalDialog = Page.Locator("app-goal-dialog");
        await goalDialog.Locator("input[formcontrolname='title']").FillAsync("Searchable Goal");
        await goalDialog.GetByTestId("goal-submit-btn").ClickAsync();
        await Expect(goalDialog).Not.ToBeVisibleAsync();

        var goalCard = Page.Locator("mat-card.goal-card", new() { HasText = "Searchable Goal" });
        await goalCard.Locator("button[aria-label='Share goal']").ClickAsync();
        var shareDialog = Page.Locator("app-share-item-dialog");
        await Expect(shareDialog).ToBeVisibleAsync();

        var searchInput = shareDialog.GetByTestId("share-identifier-input");
        await searchInput.ClickAsync();
        await searchInput.FillAsync($"find_{suffix}");

        var option = Page.GetByTestId($"user-search-option-{targetUser}");
        await Expect(option).ToBeVisibleAsync();
        await option.ClickAsync();
        await Expect(searchInput).ToHaveValueAsync(targetUser);

        await shareDialog.GetByTestId("share-invite-submit-btn").ClickAsync();
        await Expect(shareDialog).ToContainTextAsync(targetUser);

        // Non-matching query shows empty message
        await searchInput.FillAsync($"zzz_missing_{suffix}");
        await Expect(Page.GetByTestId("user-search-empty")).ToBeVisibleAsync();

        // Mobile 360px overflow check
        await Page.SetViewportSizeAsync(360, 800);
        var dialogOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(dialogOverflow, "Share dialog overflowed horizontally at 360px.");
    }
}
