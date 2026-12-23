using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class LlmWorkflowAssignmentConfiguration
    : IEntityTypeConfiguration<LlmWorkflowAssignment>
{
    public void Configure(EntityTypeBuilder<LlmWorkflowAssignment> builder)
    {
        builder.ToTable("LlmWorkflowAssignments");
        builder.HasKey(w => w.Id);

        builder.Property(w => w.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(w => w.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(w => w.Profile)
            .WithMany()
            .HasForeignKey(w => w.ProfileId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(w => w.Workflow).IsUnique();
    }
}
