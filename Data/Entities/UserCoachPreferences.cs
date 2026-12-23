using App.Core.Coach;

namespace App.Data.Entities;

public sealed class UserCoachPreferences : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public string TimeZoneId { get; set; } = "UTC";

    public string ActiveDayStartLocal { get; set; } = "07:00";

    public string ActiveDayEndLocal { get; set; } = "22:00";

    public string? QuietHoursStartLocal { get; set; } = "22:30";

    public string? QuietHoursEndLocal { get; set; } = "06:30";

    public EnergyPeakWindow EnergyPeakWindow { get; set; } = EnergyPeakWindow.Morning;

    public bool AiEnabled { get; set; } = true;

    public CoachPersonaPreset PersonaPreset { get; set; } = CoachPersonaPreset.SupportivePragmatic;

    public string? PersonalContextNote { get; set; }

    public string MorningRitualTimeLocal { get; set; } = "07:30";

    public string EveningRitualTimeLocal { get; set; } = "20:30";

    public bool EnableMorningPush { get; set; } = true;

    public bool EnableEveningPush { get; set; } = true;

    public bool EnableAtRiskNudgePush { get; set; } = true;

    public bool EnableCalendarConflictPush { get; set; } = true;

    public bool EnableWeeklyBriefPush { get; set; } = true;

    public int DefaultBufferMinutes { get; set; } = 5;

    public bool AutoProposeScheduleEnabled { get; set; } = true;

    public int AutoProposeHorizonDays { get; set; } = 7;

    public string AutoProposeTimeLocal { get; set; } = "07:00";

    public bool EnableAutoProposePush { get; set; } = true;

    public DateOnly? LastAutoProposedLocalDate { get; set; }

    public DateTimeOffset? LastAutoProposedAtUtc { get; set; }

    public bool EnableOverdueBlockReminders { get; set; } = true;

    public int OverdueBlockGraceMinutes { get; set; } = 30;

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;
}
