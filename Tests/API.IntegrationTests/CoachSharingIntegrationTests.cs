using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Notifications;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class CoachSharingIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _ownerClient = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _ownerClient = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _ownerClient.Dispose();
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
    public async Task SharingInvitations_ValidationDuplicateDeclineAndReinvite_WorkCorrectly()
    {
        var owner = await RegisterAndAuthenticateAsync(
            _ownerClient,
            "share_owner1@example.com",
            "shareowner1"
        );
        using var peerClient = _factory.CreateClient();
        var peer = await RegisterAndAuthenticateAsync(
            peerClient,
            "share_peer1@example.com",
            "sharepeer1"
        );

        var goalResp = await _ownerClient.PostAsJsonAsync(
            "/api/goals",
            new UpsertGoalRequest("Shared Marathon")
        );
        Assert.AreEqual(HttpStatusCode.Created, goalResp.StatusCode);
        var goal = (await goalResp.Content.ReadFromJsonAsync<GoalDto>())!;

        // Self-invite returns 400
        var selfInvite = await _ownerClient.PostAsJsonAsync(
            $"/api/sharing/goals/{goal.Id}/invite",
            new InviteShareMemberRequest(owner.Username, ShareRole.Collaborator)
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, selfInvite.StatusCode);

        // Unknown user returns 404
        var unknownInvite = await _ownerClient.PostAsJsonAsync(
            $"/api/sharing/goals/{goal.Id}/invite",
            new InviteShareMemberRequest("doesnotexist_user", ShareRole.Collaborator)
        );
        Assert.AreEqual(HttpStatusCode.NotFound, unknownInvite.StatusCode);

        // Invite by email succeeds
        var inviteResp = await _ownerClient.PostAsJsonAsync(
            $"/api/sharing/goals/{goal.Id}/invite",
            new InviteShareMemberRequest(peer.Email, ShareRole.Collaborator)
        );
        Assert.AreEqual(HttpStatusCode.Created, inviteResp.StatusCode);
        var invitedMember = (await inviteResp.Content.ReadFromJsonAsync<SharedMemberDto>())!;
        Assert.AreEqual(ShareStatus.Pending, invitedMember.Status);

        // Duplicate invite returns 409
        var dupInvite = await _ownerClient.PostAsJsonAsync(
            $"/api/sharing/goals/{goal.Id}/invite",
            new InviteShareMemberRequest(peer.Username, ShareRole.Viewer)
        );
        Assert.AreEqual(HttpStatusCode.Conflict, dupInvite.StatusCode);

        // Pending invitee still gets 403 on direct access
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await peerClient.GetAsync($"/api/goals/{goal.Id}")).StatusCode
        );

        // In-app notification created for invitee
        var feed = await peerClient.GetFromJsonAsync<NotificationFeedDto>("/api/notifications");
        Assert.IsNotNull(feed);
        Assert.IsTrue(feed.Items.Any(n => n.Title.Contains("shared Goal")));

        // Invitee declines
        var declineResp = await peerClient.PostAsJsonAsync(
            $"/api/sharing/invitations/{invitedMember.ShareId}/respond",
            new RespondToShareInvitationRequest(SharedItemType.Goal, Accept: false)
        );
        Assert.AreEqual(HttpStatusCode.NoContent, declineResp.StatusCode);

        // Owner can re-invite by username after decline
        var reinviteResp = await _ownerClient.PostAsJsonAsync(
            $"/api/sharing/goals/{goal.Id}/invite",
            new InviteShareMemberRequest(peer.Username, ShareRole.Collaborator)
        );
        Assert.AreEqual(HttpStatusCode.Created, reinviteResp.StatusCode);

        // Prior collaborator suggestions include peer for owner
        var suggestions = await _ownerClient.GetFromJsonAsync<List<CollaboratorSuggestionDto>>(
            "/api/sharing/collaborators"
        );
        Assert.IsNotNull(suggestions);
        Assert.IsTrue(suggestions.Any(s => s.UserId == peer.Id));
    }

    [TestMethod]
    public async Task SharedGoal_CollaboratorAndViewerPermissions_EnforcePrivacyAndUnlinkOnLeave()
    {
        await RegisterAndAuthenticateAsync(_ownerClient, "goal_owner@example.com", "goalowner");
        using var collabClient = _factory.CreateClient();
        var collab = await RegisterAndAuthenticateAsync(
            collabClient,
            "goal_collab@example.com",
            "goalcollab"
        );
        using var viewerClient = _factory.CreateClient();
        var viewer = await RegisterAndAuthenticateAsync(
            viewerClient,
            "goal_viewer@example.com",
            "goalviewer"
        );

        var areas = (await _ownerClient.GetFromJsonAsync<List<LifeAreaDto>>("/api/life-areas"))!;
        var ownerAreaId = areas[0].Id;

        var goal = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    "/api/goals",
                    new UpsertGoalRequest(
                        Title: "Read 12 Books",
                        LifeAreaId: ownerAreaId,
                        TargetValue: 12,
                        TargetUnit: "books",
                        CurrentValue: 1
                    )
                )
            ).Content.ReadFromJsonAsync<GoalDto>()
        )!;

        // Owner creates a linked habit
        var linkedHabit = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest("Read 20 pages", GoalId: goal.Id)
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        // Invite collaborator with IncludeLinkedHabits = true
        var collabInvite = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    $"/api/sharing/goals/{goal.Id}/invite",
                    new InviteShareMemberRequest(
                        collab.Username,
                        ShareRole.Collaborator,
                        IncludeLinkedHabits: true
                    )
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;

        // Invite viewer
        var viewerInvite = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    $"/api/sharing/goals/{goal.Id}/invite",
                    new InviteShareMemberRequest(viewer.Username, ShareRole.Viewer)
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;

        // Accept invites (collab accepts both goal + linked habit)
        var collabPending = (
            await collabClient.GetFromJsonAsync<List<ShareInvitationDto>>(
                "/api/sharing/invitations"
            )
        )!;
        Assert.HasCount(2, collabPending);
        foreach (var inv in collabPending)
        {
            var resp = await collabClient.PostAsJsonAsync(
                $"/api/sharing/invitations/{inv.ShareId}/respond",
                new RespondToShareInvitationRequest(inv.ItemType, true)
            );
            Assert.AreEqual(HttpStatusCode.NoContent, resp.StatusCode);
        }

        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (
                await viewerClient.PostAsJsonAsync(
                    $"/api/sharing/invitations/{viewerInvite.ShareId}/respond",
                    new RespondToShareInvitationRequest(SharedItemType.Goal, true)
                )
            ).StatusCode
        );

        // Collaborator sees goal with owner's LifeArea hidden
        var collabGoal = (await collabClient.GetFromJsonAsync<GoalDto>($"/api/goals/{goal.Id}"))!;
        Assert.AreEqual(ShareAccessRole.Collaborator, collabGoal.AccessRole);
        Assert.IsNull(collabGoal.LifeAreaId);
        Assert.AreEqual("goalowner", collabGoal.OwnerUsername);

        // Collaborator updates shared fields (must preserve owner's LifeAreaId!)
        var updateResp = await collabClient.PutAsJsonAsync(
            $"/api/goals/{goal.Id}",
            new UpsertGoalRequest("Read 15 Books", TargetValue: 15, CurrentValue: 3)
        );
        Assert.AreEqual(HttpStatusCode.OK, updateResp.StatusCode);

        var ownerGoalAfter = (
            await _ownerClient.GetFromJsonAsync<GoalDto>($"/api/goals/{goal.Id}")
        )!;
        Assert.AreEqual("Read 15 Books", ownerGoalAfter.Title);
        Assert.AreEqual(3m, ownerGoalAfter.CurrentValue);
        Assert.AreEqual(ownerAreaId, ownerGoalAfter.LifeAreaId);

        // Collaborator adds & toggles milestone
        var msResp = await collabClient.PostAsJsonAsync(
            $"/api/goals/{goal.Id}/milestones",
            new UpsertGoalMilestoneRequest("Finish Book #3")
        );
        Assert.AreEqual(HttpStatusCode.Created, msResp.StatusCode);
        var ms = (await msResp.Content.ReadFromJsonAsync<GoalMilestoneDto>())!;

        var toggleResp = await collabClient.PostAsync(
            $"/api/goals/milestones/{ms.Id}/toggle?isCompleted=true",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, toggleResp.StatusCode);

        // Collaborator links their own personal habit to the shared goal
        var collabHabit = (
            await (
                await collabClient.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest("Evening Audiobook", GoalId: goal.Id)
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;
        Assert.AreEqual(goal.Id, collabHabit.GoalId);

        // Collaborator cannot delete goal or invite members
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await collabClient.DeleteAsync($"/api/goals/{goal.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await collabClient.PostAsJsonAsync(
                    $"/api/sharing/goals/{goal.Id}/invite",
                    new InviteShareMemberRequest("someone", ShareRole.Viewer)
                )
            ).StatusCode
        );

        // Viewer can read goal, cannot edit/delete/add milestone/link habit
        var viewerGoal = (await viewerClient.GetFromJsonAsync<GoalDto>($"/api/goals/{goal.Id}"))!;
        Assert.AreEqual(ShareAccessRole.Viewer, viewerGoal.AccessRole);
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await viewerClient.PutAsJsonAsync(
                    $"/api/goals/{goal.Id}",
                    new UpsertGoalRequest("Hacked Title")
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await viewerClient.PostAsJsonAsync(
                    $"/api/goals/{goal.Id}/milestones",
                    new UpsertGoalMilestoneRequest("Blocked MS")
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await viewerClient.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest("Blocked Habit Link", GoalId: goal.Id)
                )
            ).StatusCode
        );

        // Linked habit invite was created & accepted
        var collabLinkedHabit = await collabClient.GetFromJsonAsync<HabitDto>(
            $"/api/habits/{linkedHabit.Id}"
        );
        Assert.IsNotNull(collabLinkedHabit);
        Assert.AreEqual(ShareAccessRole.Collaborator, collabLinkedHabit.AccessRole);

        // Collaborator leaves goal -> their personal habit is unlinked
        var leaveResp = await collabClient.PostAsync($"/api/sharing/goals/{goal.Id}/leave", null);
        Assert.AreEqual(HttpStatusCode.NoContent, leaveResp.StatusCode);

        var collabHabitAfter = (
            await collabClient.GetFromJsonAsync<HabitDto>($"/api/habits/{collabHabit.Id}")
        )!;
        Assert.IsNull(collabHabitAfter.GoalId);
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await collabClient.GetAsync($"/api/goals/{goal.Id}")).StatusCode
        );

        // Unused warning suppression check
        Assert.IsNotNull(collabInvite);
    }

    [TestMethod]
    public async Task SharedHabit_IndependentAndSharedCompletionAndViewerModes_WorkEndToEnd()
    {
        await RegisterAndAuthenticateAsync(_ownerClient, "hab_owner@example.com", "habowner");
        using var collabClient = _factory.CreateClient();
        var collab = await RegisterAndAuthenticateAsync(
            collabClient,
            "hab_collab@example.com",
            "habcollab"
        );
        using var viewerClient = _factory.CreateClient();
        var viewer = await RegisterAndAuthenticateAsync(
            viewerClient,
            "hab_viewer@example.com",
            "habviewer"
        );

        var todayDate = DateOnly.FromDateTime(DateTime.UtcNow);

        // 1. Independent Habit
        var indepHabit = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest("Daily Walk", SharingMode: HabitSharingMode.Independent)
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        // 2. SharedCompletion Habit
        var sharedHabit = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest(
                        "Take Out Recycling",
                        SharingMode: HabitSharingMode.SharedCompletion
                    )
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        var inv1 = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    $"/api/sharing/habits/{indepHabit.Id}/invite",
                    new InviteShareMemberRequest(collab.Username, ShareRole.Collaborator)
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;
        var inv2 = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    $"/api/sharing/habits/{sharedHabit.Id}/invite",
                    new InviteShareMemberRequest(collab.Username, ShareRole.Collaborator)
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;
        var inv3 = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    $"/api/sharing/habits/{sharedHabit.Id}/invite",
                    new InviteShareMemberRequest(viewer.Username, ShareRole.Viewer)
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;

        await collabClient.PostAsJsonAsync(
            $"/api/sharing/invitations/{inv1.ShareId}/respond",
            new RespondToShareInvitationRequest(SharedItemType.Habit, true)
        );
        await collabClient.PostAsJsonAsync(
            $"/api/sharing/invitations/{inv2.ShareId}/respond",
            new RespondToShareInvitationRequest(SharedItemType.Habit, true)
        );
        await viewerClient.PostAsJsonAsync(
            $"/api/sharing/invitations/{inv3.ShareId}/respond",
            new RespondToShareInvitationRequest(SharedItemType.Habit, true)
        );

        // Independent mode: owner logs Full, collab logs MinimumViable independently on same day
        Assert.AreEqual(
            HttpStatusCode.OK,
            (
                await _ownerClient.PostAsJsonAsync(
                    $"/api/habits/{indepHabit.Id}/logs",
                    new RecordHabitLogRequest(LocalDate: todayDate, Status: HabitLogStatus.Full)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.OK,
            (
                await collabClient.PostAsJsonAsync(
                    $"/api/habits/{indepHabit.Id}/logs",
                    new RecordHabitLogRequest(
                        LocalDate: todayDate,
                        Status: HabitLogStatus.MinimumViable
                    )
                )
            ).StatusCode
        );

        var ownerIndep = (
            await _ownerClient.GetFromJsonAsync<HabitDto>(
                $"/api/habits/{indepHabit.Id}?referenceDate={todayDate:yyyy-MM-dd}"
            )
        )!;
        var collabIndep = (
            await collabClient.GetFromJsonAsync<HabitDto>(
                $"/api/habits/{indepHabit.Id}?referenceDate={todayDate:yyyy-MM-dd}"
            )
        )!;
        Assert.AreEqual(HabitLogStatus.Full, ownerIndep.Adherence.TodayLog?.Status);
        Assert.AreEqual(HabitLogStatus.MinimumViable, collabIndep.Adherence.TodayLog?.Status);
        Assert.IsNotNull(ownerIndep.ParticipantStatuses);
        Assert.HasCount(2, ownerIndep.ParticipantStatuses);

        // Deleting collab's independent log does NOT remove owner's log
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (
                await collabClient.DeleteAsync(
                    $"/api/habits/{indepHabit.Id}/logs/{todayDate:yyyy-MM-dd}"
                )
            ).StatusCode
        );
        var ownerIndepAfter = (
            await _ownerClient.GetFromJsonAsync<HabitDto>(
                $"/api/habits/{indepHabit.Id}?referenceDate={todayDate:yyyy-MM-dd}"
            )
        )!;
        Assert.AreEqual(HabitLogStatus.Full, ownerIndepAfter.Adherence.TodayLog?.Status);

        // SharedCompletion mode: collab logs Full -> owner & viewer both see Full with LoggedByUsername
        var sharedLogResp = await collabClient.PostAsJsonAsync(
            $"/api/habits/{sharedHabit.Id}/logs",
            new RecordHabitLogRequest(LocalDate: todayDate, Status: HabitLogStatus.Full)
        );
        Assert.AreEqual(HttpStatusCode.OK, sharedLogResp.StatusCode);
        var sharedLogDto = (await sharedLogResp.Content.ReadFromJsonAsync<HabitLogDto>())!;
        Assert.AreEqual(collab.Username, sharedLogDto.LoggedByUsername);

        var ownerShared = (
            await _ownerClient.GetFromJsonAsync<HabitDto>(
                $"/api/habits/{sharedHabit.Id}?referenceDate={todayDate:yyyy-MM-dd}"
            )
        )!;
        Assert.AreEqual(HabitLogStatus.Full, ownerShared.Adherence.TodayLog?.Status);
        Assert.AreEqual(collab.Username, ownerShared.Adherence.TodayLog?.LoggedByUsername);

        // Viewer sees it in Today FollowingHabits (NOT counted in personal Summary) and cannot log
        var viewerToday = (
            await viewerClient.GetFromJsonAsync<TodayPlanDto>(
                $"/api/today?date={todayDate:yyyy-MM-dd}"
            )
        )!;
        Assert.AreEqual(0, viewerToday.Summary.TotalScheduledToday);
        Assert.IsNotNull(viewerToday.FollowingHabits);
        Assert.HasCount(1, viewerToday.FollowingHabits);
        Assert.AreEqual(
            HabitLogStatus.Full,
            viewerToday.FollowingHabits[0].Adherence.TodayLog?.Status
        );

        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await viewerClient.PostAsJsonAsync(
                    $"/api/habits/{sharedHabit.Id}/logs",
                    new RecordHabitLogRequest(LocalDate: todayDate, Status: HabitLogStatus.Full)
                )
            ).StatusCode
        );

        // Owner clears shared log -> cleared for both
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (
                await _ownerClient.DeleteAsync(
                    $"/api/habits/{sharedHabit.Id}/logs/{todayDate:yyyy-MM-dd}"
                )
            ).StatusCode
        );
        var collabSharedAfter = (
            await collabClient.GetFromJsonAsync<HabitDto>(
                $"/api/habits/{sharedHabit.Id}?referenceDate={todayDate:yyyy-MM-dd}"
            )
        )!;
        Assert.IsNull(collabSharedAfter.Adherence.TodayLog);

        // Owner switches mode and updates member role
        var modeResp = await _ownerClient.PutAsJsonAsync(
            $"/api/sharing/habits/{indepHabit.Id}/mode",
            new UpdateHabitSharingModeRequest(HabitSharingMode.SharedCompletion)
        );
        Assert.AreEqual(HttpStatusCode.OK, modeResp.StatusCode);

        var roleResp = await _ownerClient.PutAsJsonAsync(
            $"/api/sharing/habits/{indepHabit.Id}/members/{collab.Id}",
            new UpdateShareMemberRoleRequest(ShareRole.Viewer)
        );
        Assert.AreEqual(HttpStatusCode.OK, roleResp.StatusCode);

        // Now downgraded viewer cannot log
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await collabClient.PostAsJsonAsync(
                    $"/api/habits/{indepHabit.Id}/logs",
                    new RecordHabitLogRequest(LocalDate: todayDate, Status: HabitLogStatus.Full)
                )
            ).StatusCode
        );
    }

    [TestMethod]
    public async Task DeleteUser_WhoOwnsSharedGoalAndLogsSharedHabit_CleansUpGracefully()
    {
        var admin = await RegisterAndAuthenticateAsync(
            _ownerClient,
            "del_admin@example.com",
            "deladmin"
        );
        using var userClient = _factory.CreateClient();
        var user = await RegisterAndAuthenticateAsync(
            userClient,
            "del_user@example.com",
            "deluser"
        );

        // Admin shares a goal with user
        var goal = (
            await (
                await userClient.PostAsJsonAsync(
                    "/api/goals",
                    new UpsertGoalRequest("Temp Shared Goal")
                )
            ).Content.ReadFromJsonAsync<GoalDto>()
        )!;
        var invite = (
            await (
                await userClient.PostAsJsonAsync(
                    $"/api/sharing/goals/{goal.Id}/invite",
                    new InviteShareMemberRequest(admin.Username, ShareRole.Collaborator)
                )
            ).Content.ReadFromJsonAsync<SharedMemberDto>()
        )!;
        await _ownerClient.PostAsJsonAsync(
            $"/api/sharing/invitations/{invite.ShareId}/respond",
            new RespondToShareInvitationRequest(SharedItemType.Goal, true)
        );

        // Admin links a personal habit to user's shared goal
        var adminHabit = (
            await (
                await _ownerClient.PostAsJsonAsync(
                    "/api/habits",
                    new UpsertHabitRequest("Admin Linked Habit", GoalId: goal.Id)
                )
            ).Content.ReadFromJsonAsync<HabitDto>()
        )!;

        // Admin deletes user -> must succeed and unlink adminHabit.GoalId
        var delResp = await _ownerClient.DeleteAsync($"/api/account/users/{user.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, delResp.StatusCode);

        var adminHabitAfter = (
            await _ownerClient.GetFromJsonAsync<HabitDto>($"/api/habits/{adminHabit.Id}")
        )!;
        Assert.IsNull(adminHabitAfter.GoalId);
    }
}
