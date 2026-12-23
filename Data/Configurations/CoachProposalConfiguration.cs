using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class CoachProposalConfiguration : IEntityTypeConfiguration<CoachProposal>
{
    public void Configure(EntityTypeBuilder<CoachProposal> builder)
    {
        builder.ToTable("CoachProposals");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.Title).IsRequired().HasMaxLength(200);
        builder.Property(p => p.Rationale).IsRequired().HasMaxLength(1500);
        builder.Property(p => p.PayloadJson).IsRequired();
        builder.Property(p => p.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(p => p.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(p => p.User)
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(p => p.SourceBrief)
            .WithMany(b => b.Proposals)
            .HasForeignKey(p => p.SourceBriefId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(p => p.SourceMessage)
            .WithMany(m => m.Proposals)
            .HasForeignKey(p => p.SourceMessageId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(p => new
        {
            p.UserId,
            p.Status,
            p.CreatedAt,
        });
    }
}
