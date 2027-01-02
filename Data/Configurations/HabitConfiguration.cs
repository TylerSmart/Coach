using App.Core.Coach;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class HabitConfiguration : IEntityTypeConfiguration<Habit>
{
    public void Configure(EntityTypeBuilder<Habit> builder)
    {
        builder.ToTable("Habits");
        builder.HasKey(h => h.Id);

        builder.Property(h => h.Title).IsRequired().HasMaxLength(200);
        builder.Property(h => h.Description).HasMaxLength(1500);
        builder.Property(h => h.TargetValue).HasPrecision(18, 4);
        builder.Property(h => h.TargetUnit).HasMaxLength(40);
        builder.Property(h => h.MinimumViableTitle).HasMaxLength(200);
        builder.Property(h => h.MinimumViableTarget).HasPrecision(18, 4);
        builder.Property(h => h.MaxAllowedValue).HasPrecision(18, 4);
        builder.Property(h => h.CueText).HasMaxLength(250);
        builder.Property(h => h.IfThenPlan).HasMaxLength(500);
        builder.Property(h => h.WhyStatement).HasMaxLength(1000);
        builder.Property(h => h.PreferredWindowStartLocal).HasMaxLength(5);
        builder.Property(h => h.PreferredWindowEndLocal).HasMaxLength(5);
        builder.Property(h => h.PreferredWindowsJson).HasMaxLength(1000);
        builder.Property(h => h.ConflictCalendarIdsJson).HasMaxLength(4000);
        builder.Property(h => h.TargetCalendarId).HasMaxLength(512);
        builder.Property(h => h.TargetCalendarName).HasMaxLength(120);
        builder.Property(h => h.RampStepDelta).HasPrecision(18, 4);
        builder.Property(h => h.RampMaxTarget).HasPrecision(18, 4);
        builder.Property(h => h.SharingMode).HasDefaultValue(HabitSharingMode.Independent);
        builder.Property(h => h.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(h => h.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(h => h.User)
            .WithMany()
            .HasForeignKey(h => h.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(h => h.Goal)
            .WithMany(g => g.Habits)
            .HasForeignKey(h => h.GoalId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(h => h.LifeArea)
            .WithMany(a => a.Habits)
            .HasForeignKey(h => h.LifeAreaId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(h => h.RoutineStack)
            .WithMany(r => r.Habits)
            .HasForeignKey(h => h.RoutineStackId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(h => h.StackedAfterHabit)
            .WithMany()
            .HasForeignKey(h => h.StackedAfterHabitId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(h => new { h.UserId, h.IsArchived });
        builder.HasIndex(h => h.GoalId);
        builder.HasIndex(h => h.LifeAreaId);
        builder.HasIndex(h => h.RoutineStackId);
    }
}
