using System.ComponentModel.DataAnnotations;

namespace App.Core.Ai;

public sealed record LlmConnectionDto(
    Guid Id,
    string Name,
    LlmProvider Provider,
    string BaseUrl,
    bool HasApiKey,
    bool IsEnabled,
    string OllamaKeepAlive,
    bool OllamaCpuOnly,
    int MaxConcurrentRequests,
    int? RequestsPerMinute,
    int? DailyRequestQuota,
    string? LastTestStatus,
    DateTimeOffset? LastTestedAt,
    DateTimeOffset CreatedAt,
    string? ApiKeyMasked,
    bool EnableRateLimitSafeguards,
    string DailyQuotaResetTimezone,
    string DailyQuotaResetTime,
    int ModelConfigurationCount,
    DateTimeOffset ModifiedAt
);

public sealed record UpsertLlmConnectionRequest(
    [Required, MaxLength(120)] string Name,
    LlmProvider Provider,
    [Required, MaxLength(500)] string BaseUrl,
    [MaxLength(1000)] string? ApiKey = null,
    bool ClearApiKey = false,
    bool IsEnabled = true,
    [MaxLength(40)] string? OllamaKeepAlive = "5m",
    bool OllamaCpuOnly = false,
    [Range(1, 5)] int MaxConcurrentRequests = 1,
    [Range(1, 10000)] int? RequestsPerMinute = null,
    [Range(1, 1000000)] int? DailyRequestQuota = null,
    bool EnableRateLimitSafeguards = true,
    [MaxLength(64)] string DailyQuotaResetTimezone = "UTC",
    [MaxLength(10)] string DailyQuotaResetTime = "00:00"
);

public sealed record TestLlmConnectionRequest(
    Guid? ConnectionId = null,
    LlmProvider? Provider = null,
    [MaxLength(500)] string? BaseUrl = null,
    [MaxLength(1000)] string? ApiKey = null,
    bool ClearApiKey = false,
    int? TimeoutSeconds = null
);

public sealed record LlmModelConfigurationDto(
    Guid Id,
    Guid LlmConnectionId,
    string ConnectionName,
    string ModelName,
    string DisplayName,
    bool IsEnabled,
    int? MaxConcurrentRequests,
    int? RequestsPerMinute,
    int? DailyRequestQuota,
    LlmProvider Provider,
    Guid DefaultProfileId,
    int ProfileCount,
    IReadOnlyList<CoachLlmWorkflow>? AssignedWorkflows,
    int? OllamaGpuLayers,
    string? DailyQuotaResetTimezone,
    string? DailyQuotaResetTime,
    DateTimeOffset ModifiedAt
);

public sealed record UpsertLlmModelConfigurationRequest(
    [Required] Guid LlmConnectionId,
    [Required, MaxLength(200)] string ModelName,
    [MaxLength(200)] string? DisplayName = null,
    bool IsEnabled = true,
    [Range(1, 5)] int? MaxConcurrentRequests = null,
    [Range(1, 10000)] int? RequestsPerMinute = null,
    [Range(1, 1000000)] int? DailyRequestQuota = null,
    [Range(0, int.MaxValue)] int? OllamaGpuLayers = null,
    [MaxLength(64)] string? DailyQuotaResetTimezone = null,
    [MaxLength(10)] string? DailyQuotaResetTime = null
);

public sealed record LlmModelProfileDto(
    Guid Id,
    Guid ModelConfigurationId,
    string ModelName,
    string ConnectionName,
    string Name,
    bool EnableThinking,
    double? Temperature,
    double? TopP,
    int? TopK,
    int ContextWindowTokens,
    int RequestTimeoutSeconds,
    Guid ConnectionId,
    LlmProvider Provider,
    string Model,
    string Summary,
    IReadOnlyList<string>? Notes,
    bool IsDefault,
    IReadOnlyList<CoachLlmWorkflow>? AssignedWorkflows,
    DateTimeOffset ModifiedAt
);

public sealed record UpsertLlmModelProfileRequest(
    [Required] Guid ModelConfigurationId,
    [Required, MaxLength(150)] string Name,
    bool EnableThinking = false,
    [Range(0.0, 2.0)] double? Temperature = null,
    [Range(0.0, 1.0)] double? TopP = null,
    [Range(1, 1000)] int? TopK = null,
    [Range(512, 131072)] int ContextWindowTokens = LlmProfileDefaults.DefaultContextWindowTokens,
    [Range(5, 1800)] int RequestTimeoutSeconds = LlmProfileDefaults.DefaultRequestTimeoutSeconds,
    [MaxLength(500)] string? Summary = null,
    IReadOnlyList<string>? Notes = null
);

public sealed record LlmWorkflowAssignmentsDto(Guid? FastProfileId, Guid? ReasoningProfileId);

public sealed record UpdateLlmWorkflowAssignmentsRequest(
    Guid? FastProfileId,
    Guid? ReasoningProfileId
);

public sealed record LlmSettingsOverviewDto(
    IReadOnlyList<LlmConnectionDto> Connections,
    IReadOnlyList<LlmModelConfigurationDto> Models,
    IReadOnlyList<LlmModelProfileDto> Profiles,
    LlmWorkflowAssignmentsDto Workflows
);

public sealed record LlmConnectionTestResultDto(
    bool IsReachable,
    LlmProvider Provider,
    string NormalizedBaseUrl,
    int LatencyMs,
    IReadOnlyList<string> Models,
    string? ErrorMessage
);

public sealed record EffectiveLlmProfileConfig(
    Guid ConnectionId,
    Guid ModelConfigurationId,
    Guid ProfileId,
    LlmProvider Provider,
    string BaseUrl,
    string? ApiKey,
    string ModelName,
    string OllamaKeepAlive,
    bool OllamaCpuOnly,
    bool EnableThinking,
    double? Temperature,
    double? TopP,
    int? TopK,
    int ContextWindowTokens,
    int RequestTimeoutSeconds,
    int MaxConcurrentRequests,
    int? RequestsPerMinute,
    int? DailyRequestQuota,
    int? ModelMaxConcurrentRequests,
    int? ModelRequestsPerMinute,
    int? ModelDailyRequestQuota,
    bool EnableRateLimitSafeguards = true,
    int? OllamaGpuLayers = null,
    string DailyQuotaResetTimezone = "UTC",
    string DailyQuotaResetTime = "00:00",
    string? ModelDailyQuotaResetTimezone = null,
    string? ModelDailyQuotaResetTime = null
);

public sealed record LlmChatMessage(string Role, string Content);

public sealed record LlmChatResult(string Content, string Model, long ElapsedMs);

public interface ILlmSettingsService
{
    Task<LlmSettingsOverviewDto> GetOverviewAsync(CancellationToken cancellationToken = default);

    Task<LlmConnectionDto> CreateConnectionAsync(
        UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LlmConnectionDto?> UpdateConnectionAsync(
        Guid connectionId,
        UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteConnectionAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default
    );

    Task<LlmConnectionTestResultDto> ProbeConnectionAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default
    );

    Task<LlmConnectionTestResultDto> ProbeAdHocAsync(
        UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LlmConnectionTestResultDto> TestConnectionAsync(
        TestLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LlmModelConfigurationDto> CreateModelAsync(
        UpsertLlmModelConfigurationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LlmModelConfigurationDto?> UpdateModelAsync(
        Guid modelId,
        UpsertLlmModelConfigurationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteModelAsync(Guid modelId, CancellationToken cancellationToken = default);

    Task<LlmModelProfileDto> CreateProfileAsync(
        UpsertLlmModelProfileRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LlmModelProfileDto?> UpdateProfileAsync(
        Guid profileId,
        UpsertLlmModelProfileRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteProfileAsync(Guid profileId, CancellationToken cancellationToken = default);

    Task<LlmWorkflowAssignmentsDto> UpdateWorkflowAssignmentsAsync(
        UpdateLlmWorkflowAssignmentsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<EffectiveLlmProfileConfig?> ResolveWorkflowConfigAsync(
        CoachLlmWorkflow workflow,
        CancellationToken cancellationToken = default
    );
}

public interface ICoachLlmRequestGate
{
    Task<IDisposable> AcquireAsync(
        EffectiveLlmProfileConfig config,
        CancellationToken cancellationToken = default
    );
}

public interface ICoachLlmClient
{
    Task<LlmConnectionTestResultDto> ProbeAndListModelsAsync(
        LlmProvider provider,
        string baseUrl,
        string? apiKey,
        int timeoutSeconds = 15,
        CancellationToken cancellationToken = default
    );

    Task<LlmChatResult> SendChatAsync(
        EffectiveLlmProfileConfig config,
        IReadOnlyList<LlmChatMessage> messages,
        bool expectJson = false,
        CancellationToken cancellationToken = default
    );
}
