using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class ExternalCalendarEventConfiguration
    : IEntityTypeConfiguration<ExternalCalendarEvent>
{
    public void Configure(EntityTypeBuilder<ExternalCalendarEvent> builder)
    {
        builder.ToTable("ExternalCalendarEvents");
        builder.HasKey(e => e.Id);

        builder.Property(e => e.SourceType).IsRequired().HasMaxLength(32);
        builder.Property(e => e.SourceLabel).IsRequired().HasMaxLength(120);
        builder.Property(e => e.ExternalCalendarId).IsRequired().HasMaxLength(512);
        builder.Property(e => e.ExternalEventId).IsRequired().HasMaxLength(512);
        builder.Property(e => e.Title).IsRequired().HasMaxLength(500);

        builder
            .HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(e => e.CalendarConnection)
            .WithMany()
            .HasForeignKey(e => e.CalendarConnectionId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(e => e.IcsSubscription)
            .WithMany()
            .HasForeignKey(e => e.IcsSubscriptionId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(e => new
        {
            e.UserId,
            e.StartUtc,
            e.EndUtc,
        });
        builder.HasIndex(e => new { e.CalendarConnectionId, e.ExternalCalendarId });
        builder.HasIndex(e => e.IcsSubscriptionId);
    }
}
