using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class LifeAreaConfiguration : IEntityTypeConfiguration<LifeArea>
{
    public void Configure(EntityTypeBuilder<LifeArea> builder)
    {
        builder.ToTable("LifeAreas");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.Name).IsRequired().HasMaxLength(80);
        builder.Property(a => a.IconName).IsRequired().HasMaxLength(60);
        builder.Property(a => a.ColorToken).IsRequired().HasMaxLength(40);
        builder.Property(a => a.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(a => a.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(a => a.User)
            .WithMany()
            .HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(a => new { a.UserId, a.SortOrder });
    }
}
