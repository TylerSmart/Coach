using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class ScheduledBlockConfiguration : IEntityTypeConfiguration<ScheduledBlock>
{
    public void Configure(EntityTypeBuilder<ScheduledBlock> builder)
    {
        builder.ToTable("ScheduledBlocks");
        builder.HasKey(b => b.Id);

        builder.Property(b => b.Title).IsRequired().HasMaxLength(200);
        builder.Property(b => b.Notes).HasMaxLength(1000);
        builder.Property(b => b.ConflictReason).HasMaxLength(500);
        builder.Property(b => b.IgnoredConflictEventKeysJson).HasMaxLength(2000);
        builder.Property(b => b.ExternalGoogleEventId).HasMaxLength(512);
        builder.Property(b => b.ExternalGoogleCalendarId).HasMaxLength(512);
        builder.Property(b => b.AiRationale).HasMaxLength(1000);
        builder.Property(b => b.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(b => b.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(b => b.User)
            .WithMany()
            .HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(b => b.Habit)
            .WithMany()
            .HasForeignKey(b => b.HabitId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(b => b.RoutineStack)
            .WithMany()
            .HasForeignKey(b => b.RoutineStackId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(b => b.GoalMilestone)
            .WithMany()
            .HasForeignKey(b => b.GoalMilestoneId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(b => new
        {
            b.UserId,
            b.LocalDate,
            b.StartUtc,
        });
    }
}
