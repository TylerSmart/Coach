using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class DailyCheckInConfiguration : IEntityTypeConfiguration<DailyCheckIn>
{
    public void Configure(EntityTypeBuilder<DailyCheckIn> builder)
    {
        builder.ToTable("DailyCheckIns");
        builder.HasKey(c => c.Id);

        builder.Property(c => c.MorningIntention).HasMaxLength(1500);
        builder.Property(c => c.EveningReflection).HasMaxLength(2000);
        builder.Property(c => c.AiMorningBriefing).HasMaxLength(4000);
        builder.Property(c => c.AiEveningBriefing).HasMaxLength(4000);
        builder.Property(c => c.ClientMutationId).HasMaxLength(128);
        builder.Property(c => c.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(c => c.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(c => c.User)
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(c => new { c.UserId, c.LocalDate }).IsUnique();
    }
}
