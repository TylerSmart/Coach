using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class CoachAiJobConfiguration : IEntityTypeConfiguration<CoachAiJob>
{
    public void Configure(EntityTypeBuilder<CoachAiJob> builder)
    {
        builder.ToTable("CoachAiJobs");
        builder.HasKey(j => j.Id);

        builder.Property(j => j.InputJson).IsRequired();
        builder.Property(j => j.LastError).HasMaxLength(2000);
        builder.Property(j => j.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(j => j.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(j => j.User)
            .WithMany()
            .HasForeignKey(j => j.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(j => new
        {
            j.Status,
            j.NextRetryAt,
            j.CreatedAt,
        });
        builder.HasIndex(j => new { j.UserId, j.CreatedAt });
    }
}
