using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class GoalConfiguration : IEntityTypeConfiguration<Goal>
{
    public void Configure(EntityTypeBuilder<Goal> builder)
    {
        builder.ToTable("Goals");
        builder.HasKey(g => g.Id);

        builder.Property(g => g.Title).IsRequired().HasMaxLength(200);
        builder.Property(g => g.Description).HasMaxLength(2000);
        builder.Property(g => g.WhyStatement).HasMaxLength(1000);
        builder.Property(g => g.TargetValue).HasPrecision(18, 4);
        builder.Property(g => g.CurrentValue).HasPrecision(18, 4);
        builder.Property(g => g.TargetUnit).HasMaxLength(40);
        builder
            .Property(g => g.CalendarConflictMode)
            .HasDefaultValue(GoalCalendarScopeMode.Default);
        builder.Property(g => g.ConflictCalendarIdsJson).HasMaxLength(4000);
        builder.Property(g => g.CalendarReminderMode).HasDefaultValue(CalendarReminderMode.Default);
        builder.Property(g => g.TargetCalendarId).HasMaxLength(512);
        builder.Property(g => g.TargetCalendarName).HasMaxLength(120);
        builder.Property(g => g.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(g => g.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(g => g.User)
            .WithMany()
            .HasForeignKey(g => g.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(g => g.LifeArea)
            .WithMany(a => a.Goals)
            .HasForeignKey(g => g.LifeAreaId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(g => new { g.UserId, g.Status });
        builder.HasIndex(g => g.LifeAreaId);
    }
}
