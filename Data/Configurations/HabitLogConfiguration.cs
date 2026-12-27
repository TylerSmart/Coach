using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class HabitLogConfiguration : IEntityTypeConfiguration<HabitLog>
{
    public void Configure(EntityTypeBuilder<HabitLog> builder)
    {
        builder.ToTable("HabitLogs");
        builder.HasKey(l => l.Id);

        builder.Property(l => l.LoggedValue).HasPrecision(18, 4);
        builder.Property(l => l.SlipReasonTagsJson).HasMaxLength(2000);
        builder.Property(l => l.Note).HasMaxLength(1000);
        builder.Property(l => l.ClientMutationId).HasMaxLength(128);
        builder.Property(l => l.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(l => l.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(l => l.Habit)
            .WithMany(h => h.Logs)
            .HasForeignKey(l => l.HabitId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(l => l.User)
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(l => l.LoggedByUser)
            .WithMany()
            .HasForeignKey(l => l.LoggedByUserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasIndex(l => new
            {
                l.HabitId,
                l.UserId,
                l.LocalDate,
            })
            .IsUnique();
        builder.HasIndex(l => new { l.UserId, l.LocalDate });
        builder.HasIndex(l => l.LoggedByUserId);
        builder
            .HasIndex(l => new { l.UserId, l.ClientMutationId })
            .IsUnique()
            .HasFilter("[ClientMutationId] IS NOT NULL");
    }
}
