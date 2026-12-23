using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class VacationPassHabitConfiguration : IEntityTypeConfiguration<VacationPassHabit>
{
    public void Configure(EntityTypeBuilder<VacationPassHabit> builder)
    {
        builder.ToTable("VacationPassHabits");
        builder.HasKey(vh => new { vh.VacationPassId, vh.HabitId });

        builder
            .HasOne(vh => vh.VacationPass)
            .WithMany(v => v.Habits)
            .HasForeignKey(vh => vh.VacationPassId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(vh => vh.Habit)
            .WithMany()
            .HasForeignKey(vh => vh.HabitId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
