using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class WeeklyCoachingBriefConfiguration : IEntityTypeConfiguration<WeeklyCoachingBrief>
{
    public void Configure(EntityTypeBuilder<WeeklyCoachingBrief> builder)
    {
        builder.ToTable("WeeklyCoachingBriefs");
        builder.HasKey(b => b.Id);

        builder.Property(b => b.SummaryMarkdown).IsRequired();
        builder.Property(b => b.HighlightsJson).IsRequired();
        builder.Property(b => b.FrictionInsightsJson).IsRequired();
        builder.Property(b => b.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(b => b.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(b => b.User)
            .WithMany()
            .HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(b => new { b.UserId, b.CreatedAt });
    }
}
