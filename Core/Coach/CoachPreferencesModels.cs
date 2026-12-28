using System.ComponentModel.DataAnnotations;

namespace App.Core.Coach;

public sealed record UserCoachPreferencesDto(
    string TimeZoneId,
    string ActiveDayStartLocal,
    string ActiveDayEndLocal,
    string? QuietHoursStartLocal,
    string? QuietHoursEndLocal,
    EnergyPeakWindow EnergyPeakWindow,
    bool AiEnabled,
    CoachPersonaPreset PersonaPreset,
    string? PersonalContextNote,
    bool EnableAtRiskNudgePush,
    bool EnableCalendarConflictPush,
    bool EnableWeeklyBriefPush,
    int DefaultBufferMinutes,
    DateTimeOffset ModifiedAt,
    bool AutoProposeScheduleEnabled = true,
    int AutoProposeHorizonDays = 7,
    string AutoProposeTimeLocal = "07:00",
    bool EnableAutoProposePush = true,
    DateOnly? LastAutoProposedLocalDate = null,
    DateTimeOffset? LastAutoProposedAtUtc = null,
    bool EnableOverdueBlockReminders = true,
    int OverdueBlockGraceMinutes = 30,
    bool AutoWeeklyBriefEnabled = true,
    DateOnly? LastAutoWeeklyBriefLocalDate = null,
    bool HasCompletedOnboarding = false,
    bool EnableMorningMotivationPush = true,
    string MorningMotivationTimeLocal = "07:00",
    DateOnly? LastMorningMotivationLocalDate = null
);

public sealed record UpdateCoachPreferencesRequest(
    [Required, MaxLength(100)] string TimeZoneId = "UTC",
    [Required, MaxLength(5)] string ActiveDayStartLocal = "07:00",
    [Required, MaxLength(5)] string ActiveDayEndLocal = "22:00",
    [MaxLength(5)] string? QuietHoursStartLocal = "22:30",
    [MaxLength(5)] string? QuietHoursEndLocal = "06:30",
    EnergyPeakWindow EnergyPeakWindow = EnergyPeakWindow.Morning,
    bool AiEnabled = true,
    CoachPersonaPreset PersonaPreset = CoachPersonaPreset.SupportivePragmatic,
    [MaxLength(2000)] string? PersonalContextNote = null,
    bool EnableAtRiskNudgePush = true,
    bool EnableCalendarConflictPush = true,
    bool EnableWeeklyBriefPush = true,
    [Range(0, 60)] int DefaultBufferMinutes = 5,
    bool AutoProposeScheduleEnabled = true,
    [Range(1, 7)] int AutoProposeHorizonDays = 7,
    [Required, MaxLength(5)] string AutoProposeTimeLocal = "07:00",
    bool EnableAutoProposePush = true,
    bool EnableOverdueBlockReminders = true,
    [Range(5, 240)] int OverdueBlockGraceMinutes = 30,
    bool AutoWeeklyBriefEnabled = true,
    bool HasCompletedOnboarding = false,
    bool EnableMorningMotivationPush = true,
    [Required, MaxLength(5)] string MorningMotivationTimeLocal = "07:00"
);

public interface IClientTimeZoneAccessor
{
    string? GetClientTimeZoneId();
}

public interface ICoachPreferencesService
{
    Task<UserCoachPreferencesDto> GetAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<UserCoachPreferencesDto> UpdateAsync(
        Guid userId,
        UpdateCoachPreferencesRequest request,
        CancellationToken cancellationToken = default
    );

    Task<DateOnly> GetUserLocalDateAsync(
        Guid userId,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    );
}
