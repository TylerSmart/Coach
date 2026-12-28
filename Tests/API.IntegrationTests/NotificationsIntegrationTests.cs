using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Notifications;
using App.Core.Push;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class NotificationsIntegrationTests
{
    [TestMethod]
    public async Task Endpoints_RequireAuthentication()
    {
        using var factory = new AppWebApplicationFactory();
        using var client = factory.CreateClient();

        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications/unread-count")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications/preferences")).StatusCode
        );
    }

    [TestMethod]
    public async Task Welcome_Feed_ReadActions_Preferences_TimeZone_AndWebPushBridge_WorkEndToEnd()
    {
        var pushRecorder = new RecordingPushNotificationService();
        using var baseFactory = new AppWebApplicationFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPushNotificationService>();
                services.AddSingleton<IPushNotificationService>(pushRecorder);
            });
        });

        using var client = factory.CreateClient();
        var user = await RegisterAndAuthorizeAsync(client, "notif1@example.com", "notif1");

        // 1. Registration creates welcome notification (without Web Push)
        var initialFeed = await client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications");
        Assert.IsNotNull(initialFeed);
        Assert.AreEqual(1, initialFeed.UnreadCount);
        Assert.HasCount(1, initialFeed.Items);
        Assert.AreEqual(NotificationType.System, initialFeed.Items[0].Type);
        Assert.IsEmpty(pushRecorder.Sent);

        // 2. NotifyAsync creates feed item and bridges to Web Push
        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var created = await svc.NotifyAsync(
                new CreateNotificationInput(
                    user.Id,
                    NotificationType.TaskActivity,
                    "Task assigned",
                    "Review deployment checklist",
                    ActionUrl: "/dashboard",
                    DeduplicationKey: "task-1"
                )
            );
            Assert.IsTrue(created);

            // Deduplication prevents duplicate notification
            var dup = await svc.NotifyAsync(
                new CreateNotificationInput(
                    user.Id,
                    NotificationType.TaskActivity,
                    "Task assigned",
                    "Review deployment checklist",
                    ActionUrl: "/dashboard",
                    DeduplicationKey: "task-1"
                )
            );
            Assert.IsFalse(dup);
        }

        Assert.HasCount(1, pushRecorder.Sent);

        // 3. Timezone sync sets unset TimeZoneId once
        var tzResp = await client.PostAsJsonAsync(
            "/api/notifications/timezone",
            new SyncTimeZoneRequest("America/Denver")
        );
        Assert.AreEqual(HttpStatusCode.NoContent, tzResp.StatusCode);

        var tzResp2 = await client.PostAsJsonAsync(
            "/api/notifications/timezone",
            new SyncTimeZoneRequest("Europe/London")
        );
        Assert.AreEqual(HttpStatusCode.NoContent, tzResp2.StatusCode);

        var prefs = await client.GetFromJsonAsync<UserNotificationPreferenceDto>(
            "/api/notifications/preferences"
        );
        Assert.IsNotNull(prefs);
        Assert.AreEqual("America/Denver", prefs.TimeZoneId);

        // 4. Mark read & mark all read
        var feed = await client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications");
        Assert.IsNotNull(feed);
        Assert.AreEqual(2, feed.UnreadCount);

        var markOne = await client.PostAsync($"/api/notifications/{feed.Items[0].Id}/read", null);
        Assert.AreEqual(HttpStatusCode.NoContent, markOne.StatusCode);

        var countAfterOne = await client.GetFromJsonAsync<UnreadCountPayload>(
            "/api/notifications/unread-count"
        );
        Assert.AreEqual(1, countAfterOne?.UnreadCount);

        var markAll = await client.PostAsync("/api/notifications/read-all", null);
        Assert.AreEqual(HttpStatusCode.NoContent, markAll.StatusCode);

        var countAfterAll = await client.GetFromJsonAsync<UnreadCountPayload>(
            "/api/notifications/unread-count"
        );
        Assert.AreEqual(0, countAfterAll?.UnreadCount);

        // 5. Preference toggle suppresses category & quiet hours suppress Web Push bridge
        var currentUtcHour = DateTimeOffset.UtcNow.UtcDateTime.Hour;
        var nextUtcHour = (currentUtcHour + 1) % 24;
        var updatePrefResp = await client.PutAsJsonAsync(
            "/api/notifications/preferences",
            new UpdateNotificationPreferencesRequest(
                NotifyOnGeneral: true,
                NotifyOnSystem: true,
                NotifyOnTaskActivity: false,
                NotifyOnSecurity: true,
                EnableWebPush: true,
                QuietHoursStartUtc: currentUtcHour,
                QuietHoursEndUtc: nextUtcHour,
                TimeZoneId: "America/Denver"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updatePrefResp.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<INotificationService>();

            var suppressedTask = await svc.NotifyAsync(
                new CreateNotificationInput(
                    user.Id,
                    NotificationType.TaskActivity,
                    "Suppressed",
                    "Should not be created"
                )
            );
            Assert.IsFalse(suppressedTask);

            var securityCreated = await svc.NotifyAsync(
                new CreateNotificationInput(
                    user.Id,
                    NotificationType.Security,
                    "New login",
                    "Signed in from new device"
                )
            );
            Assert.IsTrue(securityCreated);
        }

        // Feed got security notification, but quiet hours suppressed Web Push bridge
        Assert.HasCount(1, pushRecorder.Sent);
    }

    [TestMethod]
    public async Task LocalCoachPreferencesQuietHours_SuppressesWebPushWhilePersistingInAppNotification()
    {
        var pushRecorder = new RecordingPushNotificationService();
        using var factory = new AppWebApplicationFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPushNotificationService>();
                services.AddSingleton<IPushNotificationService>(pushRecorder);
            });
        });
        using var client = factory.CreateClient();

        var auth = await RegisterAndAuthorizeAsync(
            client,
            "local-quiet@example.com",
            "localquietuser"
        );

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var localNow = TimeOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, denverTz).DateTime
        );
        var quietStart = localNow.AddMinutes(-30).ToString("HH:mm", CultureInfo.InvariantCulture);
        var quietEnd = localNow.AddMinutes(30).ToString("HH:mm", CultureInfo.InvariantCulture);

        // Disable legacy UTC quiet hours while setting active local quiet hours in Coach Preferences
        var notifPrefResp = await client.PutAsJsonAsync(
            "/api/notifications/preferences",
            new UpdateNotificationPreferencesRequest(
                NotifyOnGeneral: true,
                NotifyOnSystem: true,
                NotifyOnTaskActivity: true,
                NotifyOnSecurity: true,
                EnableWebPush: true,
                QuietHoursStartUtc: null,
                QuietHoursEndUtc: null,
                TimeZoneId: "America/Denver"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, notifPrefResp.StatusCode);

        var coachPrefResp = await client.PutAsJsonAsync(
            "/api/preferences",
            new UpdateCoachPreferencesRequest(
                TimeZoneId: "America/Denver",
                QuietHoursStartLocal: quietStart,
                QuietHoursEndLocal: quietEnd
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, coachPrefResp.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var created = await svc.NotifyAsync(
                new CreateNotificationInput(
                    auth.Id,
                    NotificationType.TaskActivity,
                    "Quiet hours local test",
                    "Should appear in feed but suppress Web Push."
                )
            );
            Assert.IsTrue(created);
        }

        var feed = (await client.GetFromJsonAsync<NotificationFeedDto>("/api/notifications"))!;
        Assert.IsTrue(
            feed.Items.Any(i => i.Title == "Quiet hours local test"),
            "Expected notification in in-app feed."
        );
        Assert.IsEmpty(
            pushRecorder.Sent,
            "Local Coach Preferences quiet hours should suppress Web Push."
        );
    }

    private sealed record UnreadCountPayload(int UnreadCount);

    private sealed class RecordingPushNotificationService : IPushNotificationService
    {
        public List<(Guid UserId, PushNotificationMessage Message)> Sent { get; } = [];

        public Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PushConfigDto(true, "test-key"));

        public Task<IReadOnlyList<PushSubscriptionDto>> GetUserSubscriptionsAsync(
            Guid userId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<IReadOnlyList<PushSubscriptionDto>>([]);

        public Task<PushSubscriptionDto> SubscribeAsync(
            Guid userId,
            RegisterPushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<PushSubscriptionDto?> UpdateSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            UpdatePushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<PushSubscriptionDto?>(null);

        public Task<bool> DeleteSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(false);

        public Task<bool> UnsubscribeByEndpointAsync(
            Guid userId,
            string endpoint,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(false);

        public Task<PushDispatchResultDto> SendTestToUserAsync(
            Guid userId,
            Guid? subscriptionId = null,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new PushDispatchResultDto(0, 0, 0, 0, []));

        public Task<PushDispatchResultDto> SendToUserAsync(
            Guid userId,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            Sent.Add((userId, message));
            return Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));
        }

        public Task<PushDispatchResultDto> SendToUsersAsync(
            IEnumerable<Guid> userIds,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            foreach (var id in userIds)
            {
                Sent.Add((id, message));
            }
            return Task.FromResult(new PushDispatchResultDto(Sent.Count, Sent.Count, 0, 0, []));
        }

        public Task<PushDispatchResultDto> SendToAllSubscribedUsersAsync(
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new PushDispatchResultDto(0, 0, 0, 0, []));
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
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }
}
