using App.Core.Scheduling;

namespace App.Data.Entities;

public sealed class ExternalCalendarEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public Guid? CalendarConnectionId { get; set; }

    public Guid? IcsSubscriptionId { get; set; }

    public string SourceType { get; set; } = "Google";

    public string SourceLabel { get; set; } = string.Empty;

    public string ExternalCalendarId { get; set; } = string.Empty;

    public string ExternalEventId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public DateTimeOffset StartUtc { get; set; }

    public DateTimeOffset EndUtc { get; set; }

    public bool IsAllDay { get; set; }

    public ExternalEventBusyState BusyState { get; set; } = ExternalEventBusyState.Busy;

    public bool IsCoachOwned { get; set; }

    public DateTimeOffset LastSyncedAtUtc { get; set; }

    public User User { get; set; } = null!;

    public CalendarConnection? CalendarConnection { get; set; }

    public IcsSubscription? IcsSubscription { get; set; }
}
