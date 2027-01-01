using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class GoalShareConfiguration : IEntityTypeConfiguration<GoalShare>
{
    public void Configure(EntityTypeBuilder<GoalShare> builder)
    {
        builder.ToTable("GoalShares");
        builder.HasKey(s => s.Id);

        builder.Property(s => s.TargetCalendarId).HasMaxLength(512);
        builder.Property(s => s.TargetCalendarName).HasMaxLength(120);
        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(s => s.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(s => s.Goal)
            .WithMany(g => g.Shares)
            .HasForeignKey(s => s.GoalId)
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

        builder.HasIndex(s => new { s.GoalId, s.UserId }).IsUnique();
        builder.HasIndex(s => new { s.UserId, s.Status });
    }
}
