using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class LlmModelConfigurationEntityConfiguration
    : IEntityTypeConfiguration<LlmModelConfiguration>
{
    public void Configure(EntityTypeBuilder<LlmModelConfiguration> builder)
    {
        builder.ToTable("LlmModelConfigurations");
        builder.HasKey(m => m.Id);

        builder.Property(m => m.ModelName).IsRequired().HasMaxLength(200);
        builder.Property(m => m.DisplayName).IsRequired().HasMaxLength(200);
        builder.Property(m => m.DailyQuotaResetTimezone).HasMaxLength(64);
        builder.Property(m => m.DailyQuotaResetTime).HasMaxLength(10);
        builder.Property(m => m.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(m => m.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(m => m.Connection)
            .WithMany(c => c.Models)
            .HasForeignKey(m => m.LlmConnectionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(m => new { m.LlmConnectionId, m.ModelName }).IsUnique();
    }
}
