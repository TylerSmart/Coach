using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class IcsSubscriptionConfiguration : IEntityTypeConfiguration<IcsSubscription>
{
    public void Configure(EntityTypeBuilder<IcsSubscription> builder)
    {
        builder.ToTable("IcsSubscriptions");
        builder.HasKey(s => s.Id);

        builder.Property(s => s.Name).IsRequired().HasMaxLength(120);
        builder.Property(s => s.EncryptedUrl).IsRequired().HasMaxLength(4000);
        builder.Property(s => s.UrlHostPreview).IsRequired().HasMaxLength(256);
        builder.Property(s => s.ColorToken).IsRequired().HasMaxLength(40);
        builder.Property(s => s.IncludeInDefaultConflicts).HasDefaultValue(true);
        builder.Property(s => s.LastError).HasMaxLength(1000);
        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(s => s.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => new { s.UserId, s.Name });
    }
}
