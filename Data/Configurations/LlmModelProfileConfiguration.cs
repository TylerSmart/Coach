using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class LlmModelProfileConfiguration : IEntityTypeConfiguration<LlmModelProfile>
{
    public void Configure(EntityTypeBuilder<LlmModelProfile> builder)
    {
        builder.ToTable("LlmModelProfiles");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.Name).IsRequired().HasMaxLength(150);
        builder.Property(p => p.Summary).IsRequired().HasMaxLength(500).HasDefaultValue("");
        builder.Property(p => p.NotesJson).IsRequired().HasDefaultValue("[]");
        builder.Property(p => p.IsDefault).HasDefaultValue(false);
        builder.Property(p => p.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(p => p.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(p => p.ModelConfiguration)
            .WithMany(m => m.Profiles)
            .HasForeignKey(p => p.ModelConfigurationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => new { p.ModelConfigurationId, p.Name }).IsUnique();
    }
}
