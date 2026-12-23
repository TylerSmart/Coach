namespace App.Data.Entities;

public sealed class DailyCheckIn : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public DateOnly LocalDate { get; set; }

    public string? MorningIntention { get; set; }

    public int? MorningEnergyPulse { get; set; }

    public int? MorningMoodPulse { get; set; }

    public string? EveningReflection { get; set; }

    public int? EveningEnergyPulse { get; set; }

    public int? EveningMoodPulse { get; set; }

    public string? AiMorningBriefing { get; set; }

    public string? AiEveningBriefing { get; set; }

    public string? ClientMutationId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;
}
