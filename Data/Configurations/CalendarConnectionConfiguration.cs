using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class CalendarConnectionConfiguration : IEntityTypeConfiguration<CalendarConnection>
{
    public void Configure(EntityTypeBuilder<CalendarConnection> builder)
    {
        builder.ToTable("CalendarConnections");
        builder.HasKey(c => c.Id);

        builder.Property(c => c.AccountEmail).HasMaxLength(320);
        builder.Property(c => c.EncryptedAccessToken).HasMaxLength(4000);
        builder.Property(c => c.EncryptedRefreshToken).HasMaxLength(4000);
        builder.Property(c => c.CoachCalendarId).HasMaxLength(512);
        builder.Property(c => c.CoachCalendarName).IsRequired().HasMaxLength(120);
        builder.Property(c => c.SelectedReadCalendarIdsJson).IsRequired().HasMaxLength(4000);
        builder
            .Property(c => c.GoalOnlyCalendarIdsJson)
            .IsRequired()
            .HasMaxLength(4000)
            .HasDefaultValue("[]");
        builder.Property(c => c.AvailableCalendarsJson).IsRequired();
        builder.Property(c => c.LastError).HasMaxLength(1000);
        builder.Property(c => c.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(c => c.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(c => c.User)
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(c => new { c.UserId, c.Provider }).IsUnique();
    }
}
