using App.Core.Coach;

namespace App.Data.Entities;

public sealed class HabitShare : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid HabitId { get; set; }

    public Guid UserId { get; set; }

    public Guid InvitedByUserId { get; set; }

    public ShareRole Role { get; set; } = ShareRole.Collaborator;

    public ShareStatus Status { get; set; } = ShareStatus.Pending;

    public DateTimeOffset? RespondedAtUtc { get; set; }

    public string? TargetCalendarId { get; set; }

    public string? TargetCalendarName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public Habit Habit { get; set; } = null!;

    public User User { get; set; } = null!;

    public User InvitedByUser { get; set; } = null!;
}
