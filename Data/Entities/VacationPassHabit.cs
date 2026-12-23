namespace App.Data.Entities;

public sealed class VacationPassHabit
{
    public Guid VacationPassId { get; set; }

    public Guid HabitId { get; set; }

    public VacationPass VacationPass { get; set; } = null!;

    public Habit Habit { get; set; } = null!;
}
