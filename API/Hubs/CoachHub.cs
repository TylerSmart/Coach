using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace App.API.Hubs;

public interface ICoachRealtimeClient
{
    Task CoachEvent(CoachRealtimeNotification notification);
}

public sealed record CoachRealtimeNotification(
    string EventType,
    DateTimeOffset TimestampUtc,
    object? Payload
);

public static class CoachHubGroups
{
    public static string ForUser(Guid userId) => $"coach:user:{userId:N}";
}

[Authorize]
public sealed class CoachHub : Hub<ICoachRealtimeClient>
{
    public override async Task OnConnectedAsync()
    {
        var rawId =
            Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? Context.User?.FindFirst("sub")?.Value;
        if (Guid.TryParse(rawId, out var userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, CoachHubGroups.ForUser(userId));
        }

        await base.OnConnectedAsync();
    }
}
