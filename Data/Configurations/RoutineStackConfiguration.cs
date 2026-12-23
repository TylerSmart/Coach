using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class RoutineStackConfiguration : IEntityTypeConfiguration<RoutineStack>
{
    public void Configure(EntityTypeBuilder<RoutineStack> builder)
    {
        builder.ToTable("RoutineStacks");
        builder.HasKey(r => r.Id);

        builder.Property(r => r.Name).IsRequired().HasMaxLength(120);
        builder.Property(r => r.Description).HasMaxLength(1000);
        builder.Property(r => r.PreferredWindowStartLocal).HasMaxLength(5);
        builder.Property(r => r.PreferredWindowEndLocal).HasMaxLength(5);
        builder.Property(r => r.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(r => r.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(r => r.User)
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => new { r.UserId, r.SortOrder });
    }
}
