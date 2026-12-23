using App.Core.Scheduling;

namespace App.Data.Entities;

public sealed class CalendarConnection : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public CalendarProvider Provider { get; set; } = CalendarProvider.Google;

    public string? AccountEmail { get; set; }

    public string? EncryptedAccessToken { get; set; }

    public string? EncryptedRefreshToken { get; set; }

    public DateTimeOffset? TokenExpiresAtUtc { get; set; }

    public string? CoachCalendarId { get; set; }

    public string CoachCalendarName { get; set; } = "Coach";

    public string SelectedReadCalendarIdsJson { get; set; } = "[]";

    public string GoalOnlyCalendarIdsJson { get; set; } = "[]";

    public string AvailableCalendarsJson { get; set; } = "[]";

    public DateTimeOffset? LastSyncedAtUtc { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;
}
