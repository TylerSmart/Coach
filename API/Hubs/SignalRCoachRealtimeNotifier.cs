using App.Core.Coach;
using Microsoft.AspNetCore.SignalR;

namespace App.API.Hubs;

public sealed class SignalRCoachRealtimeNotifier(
    IHubContext<CoachHub, ICoachRealtimeClient> hubContext
) : ICoachRealtimeNotifier
{
    public Task NotifyUserAsync(
        Guid userId,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default
    ) =>
        hubContext
            .Clients.Group(CoachHubGroups.ForUser(userId))
            .CoachEvent(new CoachRealtimeNotification(eventType, DateTimeOffset.UtcNow, payload));

    public Task NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default
    )
    {
        var groups = userIds.Distinct().Select(CoachHubGroups.ForUser).ToList();
        if (groups.Count == 0)
        {
            return Task.CompletedTask;
        }

        return hubContext
            .Clients.Groups(groups)
            .CoachEvent(new CoachRealtimeNotification(eventType, DateTimeOffset.UtcNow, payload));
    }
}
