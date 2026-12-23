namespace App.Data.Entities;

public sealed class RoutineStack : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? PreferredWindowStartLocal { get; set; }

    public string? PreferredWindowEndLocal { get; set; }

    public bool ScheduleAsSingleBlock { get; set; } = true;

    public bool IsArchived { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public ICollection<Habit> Habits { get; set; } = new List<Habit>();
}
