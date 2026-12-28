using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class UserCoachPreferencesConfiguration
    : IEntityTypeConfiguration<UserCoachPreferences>
{
    public void Configure(EntityTypeBuilder<UserCoachPreferences> builder)
    {
        builder.ToTable("UserCoachPreferences");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.TimeZoneId).IsRequired().HasMaxLength(100);
        builder.Property(p => p.ActiveDayStartLocal).IsRequired().HasMaxLength(5);
        builder.Property(p => p.ActiveDayEndLocal).IsRequired().HasMaxLength(5);
        builder.Property(p => p.QuietHoursStartLocal).HasMaxLength(5);
        builder.Property(p => p.QuietHoursEndLocal).HasMaxLength(5);
        builder.Property(p => p.PersonalContextNote).HasMaxLength(2000);
        builder.Property(p => p.AutoProposeScheduleEnabled).HasDefaultValue(true);
        builder.Property(p => p.AutoProposeHorizonDays).HasDefaultValue(7);
        builder
            .Property(p => p.AutoProposeTimeLocal)
            .IsRequired()
            .HasMaxLength(5)
            .HasDefaultValue("07:00");
        builder.Property(p => p.EnableAutoProposePush).HasDefaultValue(true);
        builder.Property(p => p.EnableOverdueBlockReminders).HasDefaultValue(true);
        builder.Property(p => p.OverdueBlockGraceMinutes).HasDefaultValue(30);
        builder.Property(p => p.AutoWeeklyBriefEnabled).HasDefaultValue(true);
        builder.Property(p => p.EnableMorningMotivationPush).HasDefaultValue(true);
        builder
            .Property(p => p.MorningMotivationTimeLocal)
            .IsRequired()
            .HasMaxLength(5)
            .HasDefaultValue("07:00");
        builder.Property(p => p.HasCompletedOnboarding).HasDefaultValue(false);
        builder.Property(p => p.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(p => p.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasOne(p => p.User)
            .WithOne()
            .HasForeignKey<UserCoachPreferences>(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.UserId).IsUnique();
    }
}
