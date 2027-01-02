using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class HabitShareConfiguration : IEntityTypeConfiguration<HabitShare>
{
    public void Configure(EntityTypeBuilder<HabitShare> builder)
    {
        builder.ToTable("HabitShares");
        builder.HasKey(s => s.Id);

        builder.Property(s => s.TargetCalendarId).HasMaxLength(512);
        builder.Property(s => s.TargetCalendarName).HasMaxLength(120);
        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(s => s.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(s => s.Habit)
            .WithMany(h => h.Shares)
            .HasForeignKey(s => s.HabitId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(s => s.InvitedByUser)
            .WithMany()
            .HasForeignKey(s => s.InvitedByUserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(s => new { s.HabitId, s.UserId }).IsUnique();
        builder.HasIndex(s => new { s.UserId, s.Status });
    }
}
