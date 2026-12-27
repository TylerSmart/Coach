using App.Core.Coach;

namespace App.Data.Entities;

public sealed class HabitLog : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public Guid HabitId { get; set; }

    public DateOnly LocalDate { get; set; }

    public HabitLogStatus Status { get; set; }

    public decimal? LoggedValue { get; set; }

    public int? DurationSeconds { get; set; }

    public string? SlipReasonTagsJson { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset? CompletedAtUtc { get; set; }

    public string? ClientMutationId { get; set; }

    public Guid? LoggedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public Habit Habit { get; set; } = null!;

    public User? LoggedByUser { get; set; }
}
