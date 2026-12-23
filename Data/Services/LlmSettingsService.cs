using App.Core.Ai;
using App.Core.Exceptions;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class LlmSettingsService(
    AppDbContext dbContext,
    ICoachLlmClient llmClient,
    ICalendarSecretProtector secretProtector
) : ILlmSettingsService
{
    public async Task<LlmSettingsOverviewDto> GetOverviewAsync(
        CancellationToken cancellationToken = default
    )
    {
        var connections = await dbContext
            .LlmConnections.AsNoTracking()
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        var models = await dbContext
            .LlmModelConfigurations.AsNoTracking()
            .Include(m => m.Connection)
            .OrderBy(m => m.Connection.Name)
            .ThenBy(m => m.DisplayName)
            .ToListAsync(cancellationToken);

        var profiles = await dbContext
            .LlmModelProfiles.AsNoTracking()
            .Include(p => p.ModelConfiguration)
                .ThenInclude(m => m.Connection)
            .OrderBy(p => p.ModelConfiguration.Connection.Name)
            .ThenBy(p => p.ModelConfiguration.DisplayName)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);

        var assignments = await dbContext
            .LlmWorkflowAssignments.AsNoTracking()
            .ToListAsync(cancellationToken);

        var fastId = assignments
            .FirstOrDefault(a => a.Workflow == CoachLlmWorkflow.Fast)
            ?.ProfileId;
        var reasoningId = assignments
            .FirstOrDefault(a => a.Workflow == CoachLlmWorkflow.Reasoning)
            ?.ProfileId;

        return new LlmSettingsOverviewDto(
            Connections: connections.Select(MapConnectionDto).ToList(),
            Models: models.Select(MapModelDto).ToList(),
            Profiles: profiles.Select(MapProfileDto).ToList(),
            Workflows: new LlmWorkflowAssignmentsDto(fastId, reasoningId)
        );
    }

    public async Task<LlmConnectionDto> CreateConnectionAsync(
        UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = NormalizeRequiredName(request.Name, "Connection name");
        var normalizedUrl = ValidateAndNormalizeBaseUrl(request.BaseUrl);

        var exists = await dbContext.LlmConnections.AnyAsync(
            c => c.Name == name,
            cancellationToken
        );
        if (exists)
        {
            throw new ConflictException(
                $"An LLM connection named '{name}' already exists.",
                "Duplicate connection"
            );
        }

        var conn = new LlmConnection
        {
            Name = name,
            Provider = request.Provider,
            BaseUrl = normalizedUrl,
            EncryptedApiKey = string.IsNullOrWhiteSpace(request.ApiKey)
                ? null
                : secretProtector.Protect(request.ApiKey.Trim()),
            IsEnabled = request.IsEnabled,
            OllamaKeepAlive = NormalizeKeepAlive(request.OllamaKeepAlive),
            OllamaCpuOnly = request.OllamaCpuOnly,
            MaxConcurrentRequests = Math.Clamp(request.MaxConcurrentRequests, 1, 5),
            RequestsPerMinute = request.RequestsPerMinute,
            DailyRequestQuota = request.DailyRequestQuota,
        };

        dbContext.LlmConnections.Add(conn);
        await dbContext.SaveChangesAsync(cancellationToken);
        return MapConnectionDto(conn);
    }

    public async Task<LlmConnectionDto?> UpdateConnectionAsync(
        Guid connectionId,
        UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var conn = await dbContext.LlmConnections.FirstOrDefaultAsync(
            c => c.Id == connectionId,
            cancellationToken
        );
        if (conn is null)
        {
            return null;
        }

        var name = NormalizeRequiredName(request.Name, "Connection name");
        var duplicate = await dbContext.LlmConnections.AnyAsync(
            c => c.Id != connectionId && c.Name == name,
            cancellationToken
        );
        if (duplicate)
        {
            throw new ConflictException(
                $"An LLM connection named '{name}' already exists.",
                "Duplicate connection"
            );
        }

        conn.Name = name;
        conn.Provider = request.Provider;
        conn.BaseUrl = ValidateAndNormalizeBaseUrl(request.BaseUrl);
        if (request.ClearApiKey)
        {
            conn.EncryptedApiKey = null;
        }
        else if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            conn.EncryptedApiKey = secretProtector.Protect(request.ApiKey.Trim());
        }

        conn.IsEnabled = request.IsEnabled;
        conn.OllamaKeepAlive = NormalizeKeepAlive(request.OllamaKeepAlive);
        conn.OllamaCpuOnly = request.OllamaCpuOnly;
        conn.MaxConcurrentRequests = Math.Clamp(request.MaxConcurrentRequests, 1, 5);
        conn.RequestsPerMinute = request.RequestsPerMinute;
        conn.DailyRequestQuota = request.DailyRequestQuota;

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapConnectionDto(conn);
    }

    public async Task<bool> DeleteConnectionAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default
    )
    {
        var conn = await dbContext.LlmConnections.FirstOrDefaultAsync(
            c => c.Id == connectionId,
            cancellationToken
        );
        if (conn is null)
        {
            return false;
        }

        var profileIds = await dbContext
            .LlmModelProfiles.Where(p => p.ModelConfiguration.LlmConnectionId == connectionId)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        await ClearWorkflowAssignmentsAsync(profileIds, cancellationToken);
        dbContext.LlmConnections.Remove(conn);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<LlmConnectionTestResultDto> ProbeConnectionAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default
    )
    {
        var conn = await dbContext.LlmConnections.FirstOrDefaultAsync(
            c => c.Id == connectionId,
            cancellationToken
        );
        if (conn is null)
        {
            throw new NotFoundException($"LLM connection '{connectionId}' was not found.");
        }

        var apiKey = UnprotectOptional(conn.EncryptedApiKey);
        var result = await llmClient.ProbeAndListModelsAsync(
            conn.Provider,
            conn.BaseUrl,
            apiKey,
            timeoutSeconds: 15,
            cancellationToken: cancellationToken
        );

        conn.LastTestedAt = DateTimeOffset.UtcNow;
        conn.LastTestStatus = result.IsReachable
            ? $"Connected ({result.Models.Count} model(s), {result.LatencyMs} ms)"
            : (result.ErrorMessage ?? "Unreachable");

        await dbContext.SaveChangesAsync(cancellationToken);
        return result;
    }

    public async Task<LlmConnectionTestResultDto> ProbeAdHocAsync(
        UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalizedUrl = ValidateAndNormalizeBaseUrl(request.BaseUrl);
        return await llmClient.ProbeAndListModelsAsync(
            request.Provider,
            normalizedUrl,
            string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim(),
            timeoutSeconds: 15,
            cancellationToken: cancellationToken
        );
    }

    public async Task<LlmModelConfigurationDto> CreateModelAsync(
        UpsertLlmModelConfigurationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var conn = await dbContext.LlmConnections.FirstOrDefaultAsync(
            c => c.Id == request.LlmConnectionId,
            cancellationToken
        );
        if (conn is null)
        {
            throw new NotFoundException(
                $"LLM connection '{request.LlmConnectionId}' was not found."
            );
        }

        var modelName = NormalizeRequiredName(request.ModelName, "Model name");
        var displayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? modelName
            : request.DisplayName.Trim();

        var exists = await dbContext.LlmModelConfigurations.AnyAsync(
            m => m.LlmConnectionId == conn.Id && m.ModelName == modelName,
            cancellationToken
        );
        if (exists)
        {
            throw new ConflictException(
                $"Model '{modelName}' is already configured on connection '{conn.Name}'.",
                "Duplicate model configuration"
            );
        }

        var entity = new LlmModelConfiguration
        {
            LlmConnectionId = conn.Id,
            ModelName = modelName,
            DisplayName = displayName,
            IsEnabled = request.IsEnabled,
            MaxConcurrentRequests = request.MaxConcurrentRequests,
            RequestsPerMinute = request.RequestsPerMinute,
            DailyRequestQuota = request.DailyRequestQuota,
        };

        dbContext.LlmModelConfigurations.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        entity.Connection = conn;
        return MapModelDto(entity);
    }

    public async Task<LlmModelConfigurationDto?> UpdateModelAsync(
        Guid modelId,
        UpsertLlmModelConfigurationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var entity = await dbContext
            .LlmModelConfigurations.Include(m => m.Connection)
            .FirstOrDefaultAsync(m => m.Id == modelId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var modelName = NormalizeRequiredName(request.ModelName, "Model name");
        var duplicate = await dbContext.LlmModelConfigurations.AnyAsync(
            m =>
                m.Id != modelId
                && m.LlmConnectionId == request.LlmConnectionId
                && m.ModelName == modelName,
            cancellationToken
        );
        if (duplicate)
        {
            throw new ConflictException(
                $"Model '{modelName}' is already configured on the selected connection.",
                "Duplicate model configuration"
            );
        }

        if (entity.LlmConnectionId != request.LlmConnectionId)
        {
            var newConn = await dbContext.LlmConnections.FirstOrDefaultAsync(
                c => c.Id == request.LlmConnectionId,
                cancellationToken
            );
            if (newConn is null)
            {
                throw new NotFoundException(
                    $"LLM connection '{request.LlmConnectionId}' was not found."
                );
            }
            entity.LlmConnectionId = newConn.Id;
            entity.Connection = newConn;
        }

        entity.ModelName = modelName;
        entity.DisplayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? modelName
            : request.DisplayName.Trim();
        entity.IsEnabled = request.IsEnabled;
        entity.MaxConcurrentRequests = request.MaxConcurrentRequests;
        entity.RequestsPerMinute = request.RequestsPerMinute;
        entity.DailyRequestQuota = request.DailyRequestQuota;

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapModelDto(entity);
    }

    public async Task<bool> DeleteModelAsync(
        Guid modelId,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.LlmModelConfigurations.FirstOrDefaultAsync(
            m => m.Id == modelId,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        var profileIds = await dbContext
            .LlmModelProfiles.Where(p => p.ModelConfigurationId == modelId)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        await ClearWorkflowAssignmentsAsync(profileIds, cancellationToken);
        dbContext.LlmModelConfigurations.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<LlmModelProfileDto> CreateProfileAsync(
        UpsertLlmModelProfileRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var model = await dbContext
            .LlmModelConfigurations.Include(m => m.Connection)
            .FirstOrDefaultAsync(m => m.Id == request.ModelConfigurationId, cancellationToken);
        if (model is null)
        {
            throw new NotFoundException(
                $"Model configuration '{request.ModelConfigurationId}' was not found."
            );
        }

        var name = NormalizeRequiredName(request.Name, "Profile name");
        var duplicate = await dbContext.LlmModelProfiles.AnyAsync(
            p => p.ModelConfigurationId == model.Id && p.Name == name,
            cancellationToken
        );
        if (duplicate)
        {
            throw new ConflictException(
                $"Profile '{name}' already exists for model '{model.DisplayName}'.",
                "Duplicate profile"
            );
        }

        var profile = new LlmModelProfile
        {
            ModelConfigurationId = model.Id,
            Name = name,
            EnableThinking = request.EnableThinking,
            Temperature = request.Temperature ?? 0.3,
            TopP = request.TopP,
            TopK = request.TopK,
            ContextWindowTokens = Math.Clamp(request.ContextWindowTokens, 512, 131072),
            RequestTimeoutSeconds = Math.Clamp(request.RequestTimeoutSeconds, 10, 900),
        };

        dbContext.LlmModelProfiles.Add(profile);
        await dbContext.SaveChangesAsync(cancellationToken);

        profile.ModelConfiguration = model;
        return MapProfileDto(profile);
    }

    public async Task<LlmModelProfileDto?> UpdateProfileAsync(
        Guid profileId,
        UpsertLlmModelProfileRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = await dbContext
            .LlmModelProfiles.Include(p => p.ModelConfiguration)
                .ThenInclude(m => m.Connection)
            .FirstOrDefaultAsync(p => p.Id == profileId, cancellationToken);
        if (profile is null)
        {
            return null;
        }

        var name = NormalizeRequiredName(request.Name, "Profile name");
        var duplicate = await dbContext.LlmModelProfiles.AnyAsync(
            p =>
                p.Id != profileId
                && p.ModelConfigurationId == request.ModelConfigurationId
                && p.Name == name,
            cancellationToken
        );
        if (duplicate)
        {
            throw new ConflictException(
                $"Profile '{name}' already exists for that model.",
                "Duplicate profile"
            );
        }

        if (profile.ModelConfigurationId != request.ModelConfigurationId)
        {
            var newModel = await dbContext
                .LlmModelConfigurations.Include(m => m.Connection)
                .FirstOrDefaultAsync(m => m.Id == request.ModelConfigurationId, cancellationToken);
            if (newModel is null)
            {
                throw new NotFoundException(
                    $"Model configuration '{request.ModelConfigurationId}' was not found."
                );
            }
            profile.ModelConfigurationId = newModel.Id;
            profile.ModelConfiguration = newModel;
        }

        profile.Name = name;
        profile.EnableThinking = request.EnableThinking;
        profile.Temperature = request.Temperature ?? 0.3;
        profile.TopP = request.TopP;
        profile.TopK = request.TopK;
        profile.ContextWindowTokens = Math.Clamp(request.ContextWindowTokens, 512, 131072);
        profile.RequestTimeoutSeconds = Math.Clamp(request.RequestTimeoutSeconds, 10, 900);

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapProfileDto(profile);
    }

    public async Task<bool> DeleteProfileAsync(
        Guid profileId,
        CancellationToken cancellationToken = default
    )
    {
        var profile = await dbContext.LlmModelProfiles.FirstOrDefaultAsync(
            p => p.Id == profileId,
            cancellationToken
        );
        if (profile is null)
        {
            return false;
        }

        await ClearWorkflowAssignmentsAsync([profileId], cancellationToken);
        dbContext.LlmModelProfiles.Remove(profile);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<LlmWorkflowAssignmentsDto> UpdateWorkflowAssignmentsAsync(
        UpdateLlmWorkflowAssignmentsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        await ValidateProfileExistsAsync(request.FastProfileId, cancellationToken);
        await ValidateProfileExistsAsync(request.ReasoningProfileId, cancellationToken);

        await UpsertWorkflowRowAsync(
            CoachLlmWorkflow.Fast,
            request.FastProfileId,
            cancellationToken
        );
        await UpsertWorkflowRowAsync(
            CoachLlmWorkflow.Reasoning,
            request.ReasoningProfileId,
            cancellationToken
        );

        await dbContext.SaveChangesAsync(cancellationToken);
        return new LlmWorkflowAssignmentsDto(request.FastProfileId, request.ReasoningProfileId);
    }

    public async Task<EffectiveLlmProfileConfig?> ResolveWorkflowConfigAsync(
        CoachLlmWorkflow workflow,
        CancellationToken cancellationToken = default
    )
    {
        var assignments = await dbContext
            .LlmWorkflowAssignments.AsNoTracking()
            .Include(a => a.Profile)
                .ThenInclude(p => p!.ModelConfiguration)
                    .ThenInclude(m => m.Connection)
            .ToListAsync(cancellationToken);

        var primary = assignments.FirstOrDefault(a => a.Workflow == workflow)?.Profile;
        var effective = IsUsable(primary) ? primary : null;

        if (effective is null && workflow == CoachLlmWorkflow.Reasoning)
        {
            var fast = assignments
                .FirstOrDefault(a => a.Workflow == CoachLlmWorkflow.Fast)
                ?.Profile;
            if (IsUsable(fast))
            {
                effective = fast;
            }
        }

        if (effective is null)
        {
            return null;
        }

        var model = effective.ModelConfiguration;
        var conn = model.Connection;
        return new EffectiveLlmProfileConfig(
            ConnectionId: conn.Id,
            ModelConfigurationId: model.Id,
            ProfileId: effective.Id,
            Provider: conn.Provider,
            BaseUrl: conn.BaseUrl,
            ApiKey: UnprotectOptional(conn.EncryptedApiKey),
            ModelName: model.ModelName,
            OllamaKeepAlive: conn.OllamaKeepAlive,
            OllamaCpuOnly: conn.OllamaCpuOnly,
            EnableThinking: effective.EnableThinking,
            Temperature: effective.Temperature ?? 0.3,
            TopP: effective.TopP,
            TopK: effective.TopK,
            ContextWindowTokens: effective.ContextWindowTokens,
            RequestTimeoutSeconds: effective.RequestTimeoutSeconds,
            MaxConcurrentRequests: conn.MaxConcurrentRequests,
            RequestsPerMinute: conn.RequestsPerMinute,
            DailyRequestQuota: conn.DailyRequestQuota,
            ModelMaxConcurrentRequests: model.MaxConcurrentRequests,
            ModelRequestsPerMinute: model.RequestsPerMinute,
            ModelDailyRequestQuota: model.DailyRequestQuota
        );
    }

    private static bool IsUsable(LlmModelProfile? profile) =>
        profile is not null
        && profile.ModelConfiguration.IsEnabled
        && profile.ModelConfiguration.Connection.IsEnabled;

    private async Task ValidateProfileExistsAsync(
        Guid? profileId,
        CancellationToken cancellationToken
    )
    {
        if (!profileId.HasValue)
        {
            return;
        }

        var exists = await dbContext.LlmModelProfiles.AnyAsync(
            p => p.Id == profileId.Value,
            cancellationToken
        );
        if (!exists)
        {
            throw new NotFoundException($"LLM model profile '{profileId.Value}' was not found.");
        }
    }

    private async Task UpsertWorkflowRowAsync(
        CoachLlmWorkflow workflow,
        Guid? profileId,
        CancellationToken cancellationToken
    )
    {
        var row = await dbContext.LlmWorkflowAssignments.FirstOrDefaultAsync(
            a => a.Workflow == workflow,
            cancellationToken
        );
        if (row is null)
        {
            row = new LlmWorkflowAssignment { Workflow = workflow, ProfileId = profileId };
            dbContext.LlmWorkflowAssignments.Add(row);
        }
        else
        {
            row.ProfileId = profileId;
        }
    }

    private async Task ClearWorkflowAssignmentsAsync(
        IReadOnlyList<Guid> profileIds,
        CancellationToken cancellationToken
    )
    {
        if (profileIds.Count == 0)
        {
            return;
        }

        var rows = await dbContext
            .LlmWorkflowAssignments.Where(w =>
                w.ProfileId.HasValue && profileIds.Contains(w.ProfileId.Value)
            )
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            row.ProfileId = null;
        }
    }

    private string? UnprotectOptional(string? encrypted)
    {
        if (string.IsNullOrWhiteSpace(encrypted))
        {
            return null;
        }

        try
        {
            return secretProtector.Unprotect(encrypted);
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeRequiredName(string value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException($"{label} is required.", "Validation error");
        }
        return value.Trim();
    }

    private static string ValidateAndNormalizeBaseUrl(string baseUrl)
    {
        if (
            string.IsNullOrWhiteSpace(baseUrl)
            || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            throw new DomainValidationException(
                "BaseUrl must be a valid http:// or https:// URL (e.g. http://192.168.1.50:11434).",
                "Invalid LLM URL"
            );
        }

        return baseUrl.Trim().TrimEnd('/');
    }

    private static string NormalizeKeepAlive(string? keepAlive) =>
        string.IsNullOrWhiteSpace(keepAlive) ? "5m" : keepAlive.Trim();

    private static LlmConnectionDto MapConnectionDto(LlmConnection c) =>
        new(
            c.Id,
            c.Name,
            c.Provider,
            c.BaseUrl,
            !string.IsNullOrWhiteSpace(c.EncryptedApiKey),
            c.IsEnabled,
            c.OllamaKeepAlive,
            c.OllamaCpuOnly,
            c.MaxConcurrentRequests,
            c.RequestsPerMinute,
            c.DailyRequestQuota,
            c.LastTestStatus,
            c.LastTestedAt,
            c.CreatedAt
        );

    private static LlmModelConfigurationDto MapModelDto(LlmModelConfiguration m) =>
        new(
            m.Id,
            m.LlmConnectionId,
            m.Connection.Name,
            m.ModelName,
            m.DisplayName,
            m.IsEnabled,
            m.MaxConcurrentRequests,
            m.RequestsPerMinute,
            m.DailyRequestQuota
        );

    private static LlmModelProfileDto MapProfileDto(LlmModelProfile p) =>
        new(
            p.Id,
            p.ModelConfigurationId,
            p.ModelConfiguration.DisplayName,
            p.ModelConfiguration.Connection.Name,
            p.Name,
            p.EnableThinking,
            p.Temperature,
            p.TopP,
            p.TopK,
            p.ContextWindowTokens,
            p.RequestTimeoutSeconds
        );
}
