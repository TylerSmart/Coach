using System.Globalization;
using System.Text.Json;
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
        var models = await dbContext
            .LlmModelConfigurations.Include(m => m.Connection)
            .Include(m => m.Profiles)
            .OrderBy(m => m.Connection.Name)
            .ThenBy(m => m.DisplayName)
            .ToListAsync(cancellationToken);

        var backfilled = false;
        foreach (var model in models)
        {
            if (model.Profiles.Any(p => p.IsDefault))
            {
                continue;
            }

            var existingDefaults = model.Profiles.FirstOrDefault(p =>
                string.Equals(
                    p.Name,
                    LlmProfileDefaults.DefaultDisplayName,
                    StringComparison.OrdinalIgnoreCase
                )
            );
            if (existingDefaults is not null)
            {
                existingDefaults.IsDefault = true;
                existingDefaults.Name = LlmProfileDefaults.DefaultDisplayName;
                if (string.IsNullOrWhiteSpace(existingDefaults.Summary))
                {
                    existingDefaults.Summary = "Standard model settings.";
                }
            }
            else
            {
                var def = new LlmModelProfile
                {
                    Id = Guid.NewGuid(),
                    ModelConfigurationId = model.Id,
                    Name = LlmProfileDefaults.DefaultDisplayName,
                    Summary = "Standard model settings.",
                    EnableThinking = false,
                    Temperature = null,
                    TopP = null,
                    TopK = null,
                    ContextWindowTokens = LlmProfileDefaults.DefaultContextWindowTokens,
                    RequestTimeoutSeconds = LlmProfileDefaults.DefaultRequestTimeoutSeconds,
                    NotesJson = "[]",
                    IsDefault = true,
                };
                dbContext.LlmModelProfiles.Add(def);
                model.Profiles.Add(def);
            }

            backfilled = true;
        }

        if (backfilled)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var connections = await dbContext
            .LlmConnections.AsNoTracking()
            .OrderBy(c => c.Name)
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

        var workflowsByProfile = BuildWorkflowsByProfile(fastId, reasoningId);

        var modelCountsByConnection = models
            .GroupBy(m => m.LlmConnectionId)
            .ToDictionary(g => g.Key, g => g.Count());

        var connectionDtos = connections
            .Select(c => MapConnectionDto(c, modelCountsByConnection.GetValueOrDefault(c.Id)))
            .ToList();

        var modelDtos = models
            .Select(m =>
            {
                var defaultProfile = m.Profiles.FirstOrDefault(p => p.IsDefault);
                var modelWorkflows = m
                    .Profiles.SelectMany(p => workflowsByProfile.GetValueOrDefault(p.Id) ?? [])
                    .Distinct()
                    .OrderBy(w => w)
                    .ToList();
                return MapModelDto(
                    m,
                    defaultProfile?.Id ?? Guid.Empty,
                    m.Profiles.Count,
                    modelWorkflows
                );
            })
            .ToList();

        var profileDtos = models
            .SelectMany(m =>
                m.Profiles.OrderByDescending(p => p.IsDefault)
                    .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(p => MapProfileDto(p, m, workflowsByProfile.GetValueOrDefault(p.Id)))
            )
            .ToList();

        return new LlmSettingsOverviewDto(
            Connections: connectionDtos,
            Models: modelDtos,
            Profiles: profileDtos,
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
        var resetTz = NormalizeTimezoneOrDefault(request.DailyQuotaResetTimezone, "UTC");
        var resetTime = NormalizeResetTimeOrDefault(request.DailyQuotaResetTime, "00:00");

        var normalizedName = name.ToLowerInvariant();
        var exists = await dbContext.LlmConnections.AnyAsync(
            c => c.Name.ToLower() == normalizedName,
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
            EnableRateLimitSafeguards = request.EnableRateLimitSafeguards,
            MaxConcurrentRequests = Math.Clamp(request.MaxConcurrentRequests, 1, 5),
            RequestsPerMinute = request.RequestsPerMinute,
            DailyRequestQuota = request.DailyRequestQuota,
            DailyQuotaResetTimezone = resetTz,
            DailyQuotaResetTime = resetTime,
        };

        dbContext.LlmConnections.Add(conn);
        await dbContext.SaveChangesAsync(cancellationToken);
        return MapConnectionDto(conn, 0);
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
        var normalizedName = name.ToLowerInvariant();
        var duplicate = await dbContext.LlmConnections.AnyAsync(
            c => c.Id != connectionId && c.Name.ToLower() == normalizedName,
            cancellationToken
        );
        if (duplicate)
        {
            throw new ConflictException(
                $"An LLM connection named '{name}' already exists.",
                "Duplicate connection"
            );
        }

        var normalizedUrl = ValidateAndNormalizeBaseUrl(request.BaseUrl);
        var originChanged = !HasSameOrigin(conn.BaseUrl, normalizedUrl);
        var resetTz = NormalizeTimezoneOrDefault(request.DailyQuotaResetTimezone, "UTC");
        var resetTime = NormalizeResetTimeOrDefault(request.DailyQuotaResetTime, "00:00");

        conn.Name = name;
        conn.Provider = request.Provider;
        conn.BaseUrl = normalizedUrl;
        if (request.ClearApiKey)
        {
            conn.EncryptedApiKey = null;
        }
        else if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            conn.EncryptedApiKey = secretProtector.Protect(request.ApiKey.Trim());
        }
        else if (originChanged)
        {
            conn.EncryptedApiKey = null;
        }

        conn.IsEnabled = request.IsEnabled;
        conn.OllamaKeepAlive = NormalizeKeepAlive(request.OllamaKeepAlive);
        conn.OllamaCpuOnly = request.OllamaCpuOnly;
        conn.EnableRateLimitSafeguards = request.EnableRateLimitSafeguards;
        conn.MaxConcurrentRequests = Math.Clamp(request.MaxConcurrentRequests, 1, 5);
        conn.RequestsPerMinute = request.RequestsPerMinute;
        conn.DailyRequestQuota = request.DailyRequestQuota;
        conn.DailyQuotaResetTimezone = resetTz;
        conn.DailyQuotaResetTime = resetTime;

        await dbContext.SaveChangesAsync(cancellationToken);

        var modelCount = await dbContext.LlmModelConfigurations.CountAsync(
            m => m.LlmConnectionId == conn.Id,
            cancellationToken
        );
        return MapConnectionDto(conn, modelCount);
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

    public async Task<LlmConnectionTestResultDto> TestConnectionAsync(
        TestLlmConnectionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        LlmConnection? savedConn = null;
        if (request.ConnectionId is { } connectionId)
        {
            savedConn =
                await dbContext
                    .LlmConnections.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == connectionId, cancellationToken)
                ?? throw new NotFoundException($"LLM connection '{connectionId}' was not found.");
        }

        var provider = request.Provider ?? savedConn?.Provider ?? LlmProvider.Ollama;
        string baseUrl;
        if (!string.IsNullOrWhiteSpace(request.BaseUrl))
        {
            baseUrl = ValidateAndNormalizeBaseUrl(request.BaseUrl);
        }
        else if (savedConn is not null)
        {
            baseUrl = savedConn.BaseUrl;
        }
        else
        {
            throw new DomainValidationException("BaseUrl is required.", "Invalid LLM URL");
        }

        var originChanged =
            savedConn is not null
            && !string.IsNullOrWhiteSpace(request.BaseUrl)
            && !HasSameOrigin(savedConn.BaseUrl, baseUrl);

        var apiKey =
            request.ClearApiKey ? null
            : !string.IsNullOrWhiteSpace(request.ApiKey) ? request.ApiKey.Trim()
            : (originChanged ? null : UnprotectOptional(savedConn?.EncryptedApiKey));

        var timeout = request.TimeoutSeconds ?? 15;
        return await llmClient.ProbeAndListModelsAsync(
            provider,
            baseUrl,
            apiKey,
            timeoutSeconds: timeout,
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
        var normalizedModel = modelName.ToLowerInvariant();
        var exists = await dbContext.LlmModelConfigurations.AnyAsync(
            m => m.LlmConnectionId == conn.Id && m.ModelName.ToLower() == normalizedModel,
            cancellationToken
        );
        if (exists)
        {
            throw new ConflictException(
                $"Model '{modelName}' is already configured on connection '{conn.Name}'.",
                "Duplicate model configuration"
            );
        }

        var displayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? $"{modelName} @ {conn.Name}"
            : request.DisplayName.Trim();
        var resetTz = NormalizeOptionalTimezone(request.DailyQuotaResetTimezone);
        var resetTime = NormalizeOptionalResetTime(request.DailyQuotaResetTime);

        var entity = new LlmModelConfiguration
        {
            Id = Guid.NewGuid(),
            LlmConnectionId = conn.Id,
            ModelName = modelName,
            DisplayName = displayName,
            IsEnabled = request.IsEnabled,
            OllamaGpuLayers = request.OllamaGpuLayers,
            MaxConcurrentRequests = request.MaxConcurrentRequests,
            RequestsPerMinute = request.RequestsPerMinute,
            DailyRequestQuota = request.DailyRequestQuota,
            DailyQuotaResetTimezone = resetTz,
            DailyQuotaResetTime = resetTime,
        };

        var defaultProfile = new LlmModelProfile
        {
            Id = Guid.NewGuid(),
            ModelConfigurationId = entity.Id,
            Name = LlmProfileDefaults.DefaultDisplayName,
            Summary = "Standard model settings.",
            EnableThinking = false,
            Temperature = null,
            TopP = null,
            TopK = null,
            ContextWindowTokens = LlmProfileDefaults.DefaultContextWindowTokens,
            RequestTimeoutSeconds = LlmProfileDefaults.DefaultRequestTimeoutSeconds,
            NotesJson = "[]",
            IsDefault = true,
        };

        dbContext.LlmModelConfigurations.Add(entity);
        dbContext.LlmModelProfiles.Add(defaultProfile);
        await dbContext.SaveChangesAsync(cancellationToken);

        entity.Connection = conn;
        return MapModelDto(entity, defaultProfile.Id, 1, []);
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
            .Include(m => m.Profiles)
            .FirstOrDefaultAsync(m => m.Id == modelId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var modelName = NormalizeRequiredName(request.ModelName, "Model name");
        var normalizedModel = modelName.ToLowerInvariant();
        var duplicate = await dbContext.LlmModelConfigurations.AnyAsync(
            m =>
                m.Id != modelId
                && m.LlmConnectionId == request.LlmConnectionId
                && m.ModelName.ToLower() == normalizedModel,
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

        var resetTz = NormalizeOptionalTimezone(request.DailyQuotaResetTimezone);
        var resetTime = NormalizeOptionalResetTime(request.DailyQuotaResetTime);

        entity.ModelName = modelName;
        entity.DisplayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? $"{modelName} @ {entity.Connection.Name}"
            : request.DisplayName.Trim();
        entity.IsEnabled = request.IsEnabled;
        entity.OllamaGpuLayers = request.OllamaGpuLayers;
        entity.MaxConcurrentRequests = request.MaxConcurrentRequests;
        entity.RequestsPerMinute = request.RequestsPerMinute;
        entity.DailyRequestQuota = request.DailyRequestQuota;
        entity.DailyQuotaResetTimezone = resetTz;
        entity.DailyQuotaResetTime = resetTime;

        await dbContext.SaveChangesAsync(cancellationToken);

        var workflowsByProfile = await LoadWorkflowsByProfileAsync(cancellationToken);
        var defaultProfileId = entity.Profiles.FirstOrDefault(p => p.IsDefault)?.Id ?? Guid.Empty;
        var assignedWorkflows = entity
            .Profiles.SelectMany(p => workflowsByProfile.GetValueOrDefault(p.Id) ?? [])
            .Distinct()
            .OrderBy(w => w)
            .ToList();

        return MapModelDto(entity, defaultProfileId, entity.Profiles.Count, assignedWorkflows);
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
        var normalizedName = name.ToLowerInvariant();
        var duplicate = await dbContext.LlmModelProfiles.AnyAsync(
            p => p.ModelConfigurationId == model.Id && p.Name.ToLower() == normalizedName,
            cancellationToken
        );
        if (duplicate)
        {
            throw new ConflictException(
                $"Profile '{name}' already exists for model '{model.DisplayName}'.",
                "Duplicate profile"
            );
        }

        var cleanedNotes = (request.Notes ?? [])
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .ToList();

        var profile = new LlmModelProfile
        {
            ModelConfigurationId = model.Id,
            Name = name,
            Summary = request.Summary?.Trim() ?? string.Empty,
            EnableThinking = request.EnableThinking,
            Temperature = request.Temperature,
            TopP = request.TopP,
            TopK = request.TopK,
            ContextWindowTokens = Math.Clamp(request.ContextWindowTokens, 512, 131072),
            RequestTimeoutSeconds = Math.Clamp(request.RequestTimeoutSeconds, 5, 1800),
            NotesJson = JsonSerializer.Serialize(cleanedNotes),
            IsDefault = false,
        };

        dbContext.LlmModelProfiles.Add(profile);
        await dbContext.SaveChangesAsync(cancellationToken);

        profile.ModelConfiguration = model;
        return MapProfileDto(profile, model, null);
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

        if (profile.IsDefault)
        {
            if (request.ModelConfigurationId != profile.ModelConfigurationId)
            {
                throw new DomainValidationException(
                    "The Defaults profile cannot be moved to another model.",
                    "Validation error"
                );
            }

            if (
                !string.Equals(
                    name,
                    LlmProfileDefaults.DefaultDisplayName,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                throw new DomainValidationException(
                    "The Defaults profile cannot be renamed.",
                    "Validation error"
                );
            }

            profile.Name = LlmProfileDefaults.DefaultDisplayName;
        }
        else
        {
            var normalizedName = name.ToLowerInvariant();
            var duplicate = await dbContext.LlmModelProfiles.AnyAsync(
                p =>
                    p.Id != profileId
                    && p.ModelConfigurationId == request.ModelConfigurationId
                    && p.Name.ToLower() == normalizedName,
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
                    .FirstOrDefaultAsync(
                        m => m.Id == request.ModelConfigurationId,
                        cancellationToken
                    );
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
        }

        var cleanedNotes = (request.Notes ?? [])
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .ToList();

        profile.Summary = request.Summary?.Trim() ?? string.Empty;
        profile.EnableThinking = request.EnableThinking;
        profile.Temperature = request.Temperature;
        profile.TopP = request.TopP;
        profile.TopK = request.TopK;
        profile.ContextWindowTokens = Math.Clamp(request.ContextWindowTokens, 512, 131072);
        profile.RequestTimeoutSeconds = Math.Clamp(request.RequestTimeoutSeconds, 5, 1800);
        profile.NotesJson = JsonSerializer.Serialize(cleanedNotes);

        await dbContext.SaveChangesAsync(cancellationToken);

        var workflowsByProfile = await LoadWorkflowsByProfileAsync(cancellationToken);
        return MapProfileDto(
            profile,
            profile.ModelConfiguration,
            workflowsByProfile.GetValueOrDefault(profile.Id)
        );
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

        if (profile.IsDefault)
        {
            throw new ConflictException(
                $"The '{profile.Name}' profile is the standard default for this model and cannot be deleted.",
                "Profile is undeletable"
            );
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
            Temperature: effective.Temperature,
            TopP: effective.TopP,
            TopK: effective.TopK,
            ContextWindowTokens: effective.ContextWindowTokens,
            RequestTimeoutSeconds: effective.RequestTimeoutSeconds,
            MaxConcurrentRequests: conn.MaxConcurrentRequests,
            RequestsPerMinute: conn.RequestsPerMinute,
            DailyRequestQuota: conn.DailyRequestQuota,
            ModelMaxConcurrentRequests: model.MaxConcurrentRequests,
            ModelRequestsPerMinute: model.RequestsPerMinute,
            ModelDailyRequestQuota: model.DailyRequestQuota,
            EnableRateLimitSafeguards: conn.EnableRateLimitSafeguards,
            OllamaGpuLayers: model.OllamaGpuLayers,
            DailyQuotaResetTimezone: conn.DailyQuotaResetTimezone,
            DailyQuotaResetTime: conn.DailyQuotaResetTime,
            ModelDailyQuotaResetTimezone: model.DailyQuotaResetTimezone,
            ModelDailyQuotaResetTime: model.DailyQuotaResetTime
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

    private async Task<Dictionary<Guid, List<CoachLlmWorkflow>>> LoadWorkflowsByProfileAsync(
        CancellationToken cancellationToken
    )
    {
        var assignments = await dbContext
            .LlmWorkflowAssignments.AsNoTracking()
            .ToListAsync(cancellationToken);

        var fastId = assignments
            .FirstOrDefault(a => a.Workflow == CoachLlmWorkflow.Fast)
            ?.ProfileId;
        var reasoningId = assignments
            .FirstOrDefault(a => a.Workflow == CoachLlmWorkflow.Reasoning)
            ?.ProfileId;

        return BuildWorkflowsByProfile(fastId, reasoningId);
    }

    private static Dictionary<Guid, List<CoachLlmWorkflow>> BuildWorkflowsByProfile(
        Guid? fastProfileId,
        Guid? reasoningProfileId
    )
    {
        var map = new Dictionary<Guid, List<CoachLlmWorkflow>>();
        if (fastProfileId.HasValue)
        {
            map[fastProfileId.Value] = [CoachLlmWorkflow.Fast];
        }
        if (reasoningProfileId.HasValue)
        {
            if (!map.TryGetValue(reasoningProfileId.Value, out var list))
            {
                list = [];
                map[reasoningProfileId.Value] = list;
            }
            list.Add(CoachLlmWorkflow.Reasoning);
        }
        return map;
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

    internal static bool HasSameOrigin(string? leftUrl, string? rightUrl)
    {
        if (
            !Uri.TryCreate(leftUrl?.Trim(), UriKind.Absolute, out var left)
            || !Uri.TryCreate(rightUrl?.Trim(), UriKind.Absolute, out var right)
        )
        {
            return false;
        }

        return string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.Host, right.Host, StringComparison.OrdinalIgnoreCase)
            && left.Port == right.Port;
    }

    internal static string? MaskApiKey(string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return null;
        }

        var trimmed = apiKey.Trim();
        return trimmed.Length <= 4 ? "••••••••" : "••••" + trimmed[^4..];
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

    private static string NormalizeTimezoneOrDefault(string? raw, string fallback) =>
        string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim();

    private static string? NormalizeOptionalTimezone(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

    private static string NormalizeResetTimeOrDefault(string? raw, string fallback)
    {
        var normalized = NormalizeOptionalResetTime(raw);
        return normalized ?? fallback;
    }

    private static string? NormalizeOptionalResetTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (
            !TimeOnly.TryParseExact(
                trimmed,
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed
            )
        )
        {
            throw new DomainValidationException(
                "Daily quota reset time must be in 24-hour HH:mm format.",
                "Invalid reset time"
            );
        }

        return parsed.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private LlmConnectionDto MapConnectionDto(LlmConnection c, int modelConfigurationCount)
    {
        var decrypted = UnprotectOptional(c.EncryptedApiKey);
        var hasKey = !string.IsNullOrWhiteSpace(c.EncryptedApiKey);
        return new LlmConnectionDto(
            Id: c.Id,
            Name: c.Name,
            Provider: c.Provider,
            BaseUrl: c.BaseUrl,
            HasApiKey: hasKey,
            IsEnabled: c.IsEnabled,
            OllamaKeepAlive: c.OllamaKeepAlive,
            OllamaCpuOnly: c.OllamaCpuOnly,
            MaxConcurrentRequests: c.MaxConcurrentRequests,
            RequestsPerMinute: c.RequestsPerMinute,
            DailyRequestQuota: c.DailyRequestQuota,
            LastTestStatus: c.LastTestStatus,
            LastTestedAt: c.LastTestedAt,
            CreatedAt: c.CreatedAt,
            ApiKeyMasked: hasKey ? MaskApiKey(decrypted ?? "****") : null,
            EnableRateLimitSafeguards: c.EnableRateLimitSafeguards,
            DailyQuotaResetTimezone: c.DailyQuotaResetTimezone,
            DailyQuotaResetTime: c.DailyQuotaResetTime,
            ModelConfigurationCount: modelConfigurationCount,
            ModifiedAt: c.ModifiedAt
        );
    }

    private static LlmModelConfigurationDto MapModelDto(
        LlmModelConfiguration m,
        Guid defaultProfileId,
        int profileCount,
        IReadOnlyList<CoachLlmWorkflow>? assignedWorkflows
    ) =>
        new(
            Id: m.Id,
            LlmConnectionId: m.LlmConnectionId,
            ConnectionName: m.Connection.Name,
            ModelName: m.ModelName,
            DisplayName: m.DisplayName,
            IsEnabled: m.IsEnabled,
            MaxConcurrentRequests: m.MaxConcurrentRequests,
            RequestsPerMinute: m.RequestsPerMinute,
            DailyRequestQuota: m.DailyRequestQuota,
            Provider: m.Connection.Provider,
            DefaultProfileId: defaultProfileId,
            ProfileCount: profileCount,
            AssignedWorkflows: assignedWorkflows ?? [],
            OllamaGpuLayers: m.OllamaGpuLayers,
            DailyQuotaResetTimezone: m.DailyQuotaResetTimezone,
            DailyQuotaResetTime: m.DailyQuotaResetTime,
            ModifiedAt: m.ModifiedAt
        );

    private static LlmModelProfileDto MapProfileDto(
        LlmModelProfile p,
        LlmModelConfiguration model,
        IReadOnlyList<CoachLlmWorkflow>? assignedWorkflows
    )
    {
        IReadOnlyList<string> notes;
        try
        {
            notes = JsonSerializer.Deserialize<List<string>>(p.NotesJson) ?? [];
        }
        catch
        {
            notes = [];
        }

        return new LlmModelProfileDto(
            Id: p.Id,
            ModelConfigurationId: p.ModelConfigurationId,
            ModelName: model.DisplayName,
            ConnectionName: model.Connection.Name,
            Name: p.Name,
            EnableThinking: p.EnableThinking,
            Temperature: p.Temperature,
            TopP: p.TopP,
            TopK: p.TopK,
            ContextWindowTokens: p.ContextWindowTokens,
            RequestTimeoutSeconds: p.RequestTimeoutSeconds,
            ConnectionId: model.LlmConnectionId,
            Provider: model.Connection.Provider,
            Model: model.ModelName,
            Summary: p.Summary,
            Notes: notes,
            IsDefault: p.IsDefault,
            AssignedWorkflows: assignedWorkflows ?? [],
            ModifiedAt: p.ModifiedAt
        );
    }
}
