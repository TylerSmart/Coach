using App.Core.Ai;

namespace App.Data.Entities;

public sealed class LlmConnection : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public LlmProvider Provider { get; set; } = LlmProvider.Ollama;

    public string BaseUrl { get; set; } = string.Empty;

    public string? EncryptedApiKey { get; set; }

    public bool IsEnabled { get; set; } = true;

    public string OllamaKeepAlive { get; set; } = "5m";

    public bool OllamaCpuOnly { get; set; }

    public bool EnableRateLimitSafeguards { get; set; } = true;

    public int MaxConcurrentRequests { get; set; } = 1;

    public int? RequestsPerMinute { get; set; }

    public int? DailyRequestQuota { get; set; }

    public string DailyQuotaResetTimezone { get; set; } = "UTC";

    public string DailyQuotaResetTime { get; set; } = "00:00";

    public string? LastTestStatus { get; set; }

    public DateTimeOffset? LastTestedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public ICollection<LlmModelConfiguration> Models { get; set; } =
        new List<LlmModelConfiguration>();
}
