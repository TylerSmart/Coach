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
}
