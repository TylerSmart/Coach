namespace App.Data.Entities;

public sealed class LlmModelConfiguration : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid LlmConnectionId { get; set; }

    public string ModelName { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public int? OllamaGpuLayers { get; set; }

    public int? MaxConcurrentRequests { get; set; }

    public int? RequestsPerMinute { get; set; }

    public int? DailyRequestQuota { get; set; }

    public string? DailyQuotaResetTimezone { get; set; }

    public string? DailyQuotaResetTime { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public LlmConnection Connection { get; set; } = null!;

    public ICollection<LlmModelProfile> Profiles { get; set; } = new List<LlmModelProfile>();
}
