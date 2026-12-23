namespace App.Data.Entities;

public sealed class LifeArea : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string IconName { get; set; } = "category";

    public string ColorToken { get; set; } = "primary";

    public int SortOrder { get; set; }

    public bool IsArchived { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public ICollection<Goal> Goals { get; set; } = new List<Goal>();

    public ICollection<Habit> Habits { get; set; } = new List<Habit>();
}
