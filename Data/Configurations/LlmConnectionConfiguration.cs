using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class LlmConnectionConfiguration : IEntityTypeConfiguration<LlmConnection>
{
    public void Configure(EntityTypeBuilder<LlmConnection> builder)
    {
        builder.ToTable("LlmConnections");
        builder.HasKey(c => c.Id);

        builder.Property(c => c.Name).IsRequired().HasMaxLength(120);
        builder.Property(c => c.BaseUrl).IsRequired().HasMaxLength(500);
        builder.Property(c => c.EncryptedApiKey).HasMaxLength(4000);
        builder.Property(c => c.OllamaKeepAlive).IsRequired().HasMaxLength(40);
        builder.Property(c => c.EnableRateLimitSafeguards).HasDefaultValue(true);
        builder
            .Property(c => c.DailyQuotaResetTimezone)
            .IsRequired()
            .HasMaxLength(64)
            .HasDefaultValue("UTC");
        builder
            .Property(c => c.DailyQuotaResetTime)
            .IsRequired()
            .HasMaxLength(10)
            .HasDefaultValue("00:00");
        builder.Property(c => c.LastTestStatus).HasMaxLength(500);
        builder.Property(c => c.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(c => c.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(c => c.Name).IsUnique();
    }
}
