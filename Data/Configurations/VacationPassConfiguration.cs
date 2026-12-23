using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class VacationPassConfiguration : IEntityTypeConfiguration<VacationPass>
{
    public void Configure(EntityTypeBuilder<VacationPass> builder)
    {
        builder.ToTable("VacationPasses");
        builder.HasKey(v => v.Id);

        builder.Property(v => v.Title).IsRequired().HasMaxLength(120);
        builder.Property(v => v.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(v => v.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(v => v.User)
            .WithMany()
            .HasForeignKey(v => v.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(v => new
        {
            v.UserId,
            v.StartDate,
            v.EndDate,
        });
    }
}
