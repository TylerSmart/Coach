using System.Collections.Concurrent;
using System.Text.Json;
using App.Core.Ai;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class CoachAiService(
    AppDbContext dbContext,
    ILlmSettingsService llmSettingsService,
    ICoachLlmClient llmClient,
    ICoachPreferencesService preferencesService,
    IGoalService goalService,
    IHabitService habitService,
    ITodayService todayService,
    IScheduleService scheduleService,
    INotificationService notificationService,
    ICoachRealtimeNotifier realtimeNotifier
) : ICoachAiService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private sealed record AiGoalArchitectOutput(
        string? GoalTitle,
        string? Description,
        string? WhyStatement,
        int? TargetOffsetDays,
        List<AiGoalArchitectMilestoneOutput>? Milestones,
        List<AiGoalArchitectHabitOutput>? Habits
    );

    private sealed record AiGoalArchitectMilestoneOutput(string? Title, int? TargetOffsetDays);

    private sealed record AiGoalArchitectHabitOutput(
        string? Title,
        HabitKind? Kind,
        HabitCadenceType? CadenceType,
        int? TimesPerWeekTarget,
        decimal? TargetValue,
        string? TargetUnit,
        string? MinimumViableTitle,
        string? CueText,
        string? IfThenPlan,
        string? WhyStatement,
        int? EstimatedMinutes,
        int? WeekdaysMask = null,
        bool? AutoScheduleEnabled = null
    );

    private sealed record AiWeeklyBriefOutput(
        string? SummaryMarkdown,
        List<string>? Highlights,
        List<string>? FrictionInsights,
        List<AiProposalOutput>? Proposals
    );

    private sealed record AiChatOutput(string? Reply, List<AiProposalOutput>? Proposals);

    private sealed record AiScheduleAdviceOutput(
        string? Summary,
        List<string>? Suggestions,
        List<AiProposalOutput>? Proposals
    );

    private sealed record AiSosOutput(string? Message, List<string>? ActionSteps);

    private sealed record AiMorningMotivationOutput(string? Title, string? Body);

    private static readonly ConcurrentDictionary<
        (Guid UserId, DateOnly LocalDate, string BaseUrl),
        DateTimeOffset
    > MorningMotivationHostCooldown = new();

    private sealed record AiProposalOutput(
        string? Type,
        string? Title,
        string? Rationale,
        Guid? HabitId,
        Guid? BlockId,
        decimal? NewTargetValue,
        int? NewEstimatedMinutes,
        string? PreferredWindowStartLocal,
        string? PreferredWindowEndLocal,
        string? MinimumViableTitle,
        decimal? MinimumViableTarget,
        string? NewHabitTitle,
        HabitKind? NewHabitKind,
        string? NewHabitCueText,
        string? NewHabitIfThenPlan,
        ConflictResolutionAction? ResolutionAction
    );

    public async Task<CoachAiStatusDto> GetStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var fast = await llmSettingsService.ResolveWorkflowConfigAsync(
            CoachLlmWorkflow.Fast,
            cancellationToken
        );
        var reasoning = await llmSettingsService.ResolveWorkflowConfigAsync(
            CoachLlmWorkflow.Reasoning,
            cancellationToken
        );

        return new CoachAiStatusDto(
            UserAiEnabled: prefs.AiEnabled,
            FastWorkflowConfigured: fast is not null,
            ReasoningWorkflowConfigured: reasoning is not null,
            PersonaPreset: prefs.PersonaPreset,
            PersonalContextNote: prefs.PersonalContextNote
        );
    }

    public async Task<CoachAiJobDto> EnqueueGoalArchitectAsync(
        Guid userId,
        GoalArchitectRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            throw new DomainValidationException(
                "Please describe the goal you want to design.",
                "Prompt required"
            );
        }

        if (request.LifeAreaId.HasValue)
        {
            var areaExists = await dbContext.LifeAreas.AnyAsync(
                a => a.Id == request.LifeAreaId.Value && a.UserId == userId,
                cancellationToken
            );
            if (!areaExists)
            {
                throw new NotFoundException(
                    $"Life area '{request.LifeAreaId.Value}' was not found."
                );
            }
        }

        var job = new CoachAiJob
        {
            UserId = userId,
            JobType = CoachAiJobType.GoalArchitect,
            Workflow = CoachLlmWorkflow.Reasoning,
            Status = CoachAiJobStatus.Queued,
            InputJson = JsonSerializer.Serialize(request, JsonOptions),
        };

        dbContext.CoachAiJobs.Add(job);
        await dbContext.SaveChangesAsync(cancellationToken);

        await ProcessJobAsync(job.Id, cancellationToken);
        var refreshed = await dbContext
            .CoachAiJobs.AsNoTracking()
            .FirstAsync(j => j.Id == job.Id, cancellationToken);
        return MapJobDto(refreshed);
    }

    public async Task<CoachAiJobDto> EnqueueWeeklyBriefAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var job = new CoachAiJob
        {
            UserId = userId,
            JobType = CoachAiJobType.WeeklyBrief,
            Workflow = CoachLlmWorkflow.Reasoning,
            Status = CoachAiJobStatus.Queued,
            InputJson = "{}",
        };

        dbContext.CoachAiJobs.Add(job);
        await dbContext.SaveChangesAsync(cancellationToken);

        await ProcessJobAsync(job.Id, cancellationToken);
        var refreshed = await dbContext
            .CoachAiJobs.AsNoTracking()
            .FirstAsync(j => j.Id == job.Id, cancellationToken);
        return MapJobDto(refreshed);
    }

    public async Task<bool> ProcessJobAsync(
        Guid jobId,
        CancellationToken cancellationToken = default
    )
    {
        var job = await dbContext.CoachAiJobs.FirstOrDefaultAsync(
            j => j.Id == jobId,
            cancellationToken
        );
        if (
            job is null
            || job.Status
                is CoachAiJobStatus.Succeeded
                    or CoachAiJobStatus.Failed
                    or CoachAiJobStatus.Cancelled
        )
        {
            return false;
        }

        job.Status = CoachAiJobStatus.Processing;
        job.StartedAt ??= DateTimeOffset.UtcNow;
        job.AttemptCount++;
        await dbContext.SaveChangesAsync(cancellationToken);

        var prefs = await preferencesService.GetAsync(job.UserId, cancellationToken);
        var localToday = CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);
        var config = prefs.AiEnabled
            ? await llmSettingsService.ResolveWorkflowConfigAsync(job.Workflow, cancellationToken)
            : null;

        try
        {
            switch (job.JobType)
            {
                case CoachAiJobType.GoalArchitect:
                {
                    var req =
                        JsonSerializer.Deserialize<GoalArchitectRequest>(job.InputJson, JsonOptions)
                        ?? new GoalArchitectRequest("Structured Habit Plan");
                    GoalArchitectDraftDto draft;
                    if (!prefs.AiEnabled || config is null)
                    {
                        draft = CoachPromptBuilder.BuildFallbackGoalArchitectDraft(
                            req.Prompt,
                            req.LifeAreaId,
                            localToday,
                            !prefs.AiEnabled
                                ? "AI coaching is disabled in preferences — generated deterministic starter plan."
                                : "No local LLM workflow assigned yet — generated deterministic starter plan."
                        );
                    }
                    else
                    {
                        draft = await RunLlmGoalArchitectAsync(
                            job.UserId,
                            prefs,
                            config,
                            req,
                            localToday,
                            cancellationToken
                        );
                    }

                    job.ResultJson = JsonSerializer.Serialize(draft, JsonOptions);
                    job.Status = CoachAiJobStatus.Succeeded;
                    job.CompletedAt = DateTimeOffset.UtcNow;
                    job.LastError = null;
                    job.NextRetryAt = null;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await realtimeNotifier.NotifyUserAsync(
                        job.UserId,
                        CoachRealtimeEvents.AiJobUpdated,
                        MapJobDto(job),
                        cancellationToken
                    );
                    return true;
                }
                case CoachAiJobType.WeeklyBrief:
                {
                    var brief =
                        (!prefs.AiEnabled || config is null)
                            ? await CreateFallbackWeeklyBriefAsync(
                                job.UserId,
                                prefs,
                                localToday,
                                cancellationToken
                            )
                            : await RunLlmWeeklyBriefAsync(
                                job.UserId,
                                prefs,
                                config,
                                localToday,
                                cancellationToken
                            );

                    job.ResultEntityId = brief.Id;
                    job.ResultJson = JsonSerializer.Serialize(brief, JsonOptions);
                    job.Status = CoachAiJobStatus.Succeeded;
                    job.CompletedAt = DateTimeOffset.UtcNow;
                    job.LastError = null;
                    job.NextRetryAt = null;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await realtimeNotifier.NotifyUserAsync(
                        job.UserId,
                        CoachRealtimeEvents.AiJobUpdated,
                        MapJobDto(job),
                        cancellationToken
                    );
                    await NotifyWeeklyBriefReadyAsync(job.UserId, prefs, brief, cancellationToken);
                    return true;
                }
                default:
                    job.Status = CoachAiJobStatus.Failed;
                    job.LastError = $"Unsupported async job type: {job.JobType}";
                    job.CompletedAt = DateTimeOffset.UtcNow;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    return false;
            }
        }
        catch (LlmHostUnavailableException ex)
        {
            if (job.AttemptCount >= job.MaxAttempts)
            {
                // Complete gracefully with deterministic fallback after max retries
                if (job.JobType == CoachAiJobType.GoalArchitect)
                {
                    var req =
                        JsonSerializer.Deserialize<GoalArchitectRequest>(job.InputJson, JsonOptions)
                        ?? new GoalArchitectRequest("Habit Plan");
                    var draft = CoachPromptBuilder.BuildFallbackGoalArchitectDraft(
                        req.Prompt,
                        req.LifeAreaId,
                        localToday,
                        $"Local LLM host remained unavailable ({ex.Message}) — generated deterministic plan."
                    );
                    job.ResultJson = JsonSerializer.Serialize(draft, JsonOptions);
                    job.Status = CoachAiJobStatus.Succeeded;
                    job.CompletedAt = DateTimeOffset.UtcNow;
                    job.LastError = ex.Message;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await realtimeNotifier.NotifyUserAsync(
                        job.UserId,
                        CoachRealtimeEvents.AiJobUpdated,
                        MapJobDto(job),
                        cancellationToken
                    );
                    return true;
                }

                if (job.JobType == CoachAiJobType.WeeklyBrief)
                {
                    var brief = await CreateFallbackWeeklyBriefAsync(
                        job.UserId,
                        prefs,
                        localToday,
                        cancellationToken
                    );
                    job.ResultEntityId = brief.Id;
                    job.ResultJson = JsonSerializer.Serialize(brief, JsonOptions);
                    job.Status = CoachAiJobStatus.Succeeded;
                    job.CompletedAt = DateTimeOffset.UtcNow;
                    job.LastError = ex.Message;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await realtimeNotifier.NotifyUserAsync(
                        job.UserId,
                        CoachRealtimeEvents.AiJobUpdated,
                        MapJobDto(job),
                        cancellationToken
                    );
                    await NotifyWeeklyBriefReadyAsync(job.UserId, prefs, brief, cancellationToken);
                    return true;
                }
            }

            var backoffSeconds = Math.Min(1800, 15 * (1 << Math.Min(job.AttemptCount - 1, 6)));
            job.Status = CoachAiJobStatus.WaitingForLlmHost;
            job.NextRetryAt = DateTimeOffset.UtcNow.AddSeconds(backoffSeconds);
            job.LastError = ex.Message;
            await dbContext.SaveChangesAsync(cancellationToken);
            await realtimeNotifier.NotifyUserAsync(
                job.UserId,
                CoachRealtimeEvents.AiJobUpdated,
                MapJobDto(job),
                cancellationToken
            );
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            job.Status = CoachAiJobStatus.Failed;
            job.LastError = ex.Message;
            job.CompletedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            await realtimeNotifier.NotifyUserAsync(
                job.UserId,
                CoachRealtimeEvents.AiJobUpdated,
                MapJobDto(job),
                cancellationToken
            );
            return false;
        }
    }

    public async Task<int> ProcessDueJobsAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var dueJobIds = await dbContext
            .CoachAiJobs.AsNoTracking()
            .Where(j =>
                j.Status == CoachAiJobStatus.Queued
                || (
                    j.Status == CoachAiJobStatus.WaitingForLlmHost
                    && (j.NextRetryAt == null || j.NextRetryAt <= now)
                )
            )
            .OrderBy(j => j.CreatedAt)
            .Take(5)
            .Select(j => j.Id)
            .ToListAsync(cancellationToken);

        var processedCount = 0;
        foreach (var id in dueJobIds)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            if (await ProcessJobAsync(id, cancellationToken))
            {
                processedCount++;
            }
        }

        return processedCount;
    }

    private async Task NotifyWeeklyBriefReadyAsync(
        Guid userId,
        UserCoachPreferencesDto prefs,
        WeeklyCoachingBriefDto brief,
        CancellationToken cancellationToken
    )
    {
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.BriefReady,
            brief,
            cancellationToken
        );

        if (prefs.EnableWeeklyBriefPush)
        {
            await notificationService.NotifyAsync(
                new CreateNotificationInput(
                    UserId: userId,
                    Type: NotificationType.General,
                    Title: "Your Weekly Coaching Brief is ready",
                    Body: "Review your pattern insights and 1-click habit adjustments in Coach.",
                    ActionUrl: "/coach",
                    DeduplicationKey: $"coach-weekly-brief-{brief.Id:N}",
                    BridgeToWebPush: true
                ),
                cancellationToken
            );
        }
    }

    public async Task<CoachAiJobDto?> GetJobAsync(
        Guid userId,
        Guid jobId,
        CancellationToken cancellationToken = default
    )
    {
        var job = await dbContext
            .CoachAiJobs.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId && j.UserId == userId, cancellationToken);
        return job is null ? null : MapJobDto(job);
    }

    public async Task<IReadOnlyList<CoachAiJobDto>> ListJobsAsync(
        Guid userId,
        int limit = 20,
        CancellationToken cancellationToken = default
    )
    {
        var clamped = Math.Clamp(limit, 1, 50);
        var jobs = await dbContext
            .CoachAiJobs.AsNoTracking()
            .Where(j => j.UserId == userId)
            .OrderByDescending(j => j.CreatedAt)
            .Take(clamped)
            .ToListAsync(cancellationToken);

        return jobs.Select(MapJobDto).ToList();
    }

    public async Task<IReadOnlyList<WeeklyCoachingBriefDto>> GetWeeklyBriefsAsync(
        Guid userId,
        int limit = 12,
        CancellationToken cancellationToken = default
    )
    {
        var clamped = Math.Clamp(limit, 1, 50);
        var briefs = await dbContext
            .WeeklyCoachingBriefs.AsNoTracking()
            .Include(b => b.Proposals)
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .Take(clamped)
            .ToListAsync(cancellationToken);

        return briefs.Select(MapBriefDto).ToList();
    }

    public async Task<WeeklyCoachingBriefDto?> GetLatestWeeklyBriefAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var brief = await dbContext
            .WeeklyCoachingBriefs.AsNoTracking()
            .Include(b => b.Proposals)
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return brief is null ? null : MapBriefDto(brief);
    }

    public async Task<IReadOnlyList<CoachProposalDto>> ListProposalsAsync(
        Guid userId,
        CoachProposalStatus? status = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.CoachProposals.AsNoTracking().Where(p => p.UserId == userId);
        if (status.HasValue)
        {
            query = query.Where(p => p.Status == status.Value);
        }

        var items = await query.OrderByDescending(p => p.CreatedAt).ToListAsync(cancellationToken);
        return items.Select(MapProposalDto).ToList();
    }

    public async Task<RespondToProposalResultDto?> RespondToProposalAsync(
        Guid userId,
        Guid proposalId,
        bool accept,
        CancellationToken cancellationToken = default
    )
    {
        var proposal = await dbContext.CoachProposals.FirstOrDefaultAsync(
            p => p.Id == proposalId,
            cancellationToken
        );
        if (proposal is null)
        {
            return null;
        }

        if (proposal.UserId != userId)
        {
            throw new ForbiddenException("You cannot modify another user's coaching proposal.");
        }

        if (proposal.Status != CoachProposalStatus.Pending)
        {
            throw new ConflictException(
                $"Proposal '{proposal.Title}' has already been {proposal.Status}.",
                "Proposal already resolved"
            );
        }

        if (!accept)
        {
            proposal.Status = CoachProposalStatus.Dismissed;
            proposal.RespondedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            var dto = MapProposalDto(proposal);
            await realtimeNotifier.NotifyUserAsync(
                userId,
                CoachRealtimeEvents.ProposalUpdated,
                dto,
                cancellationToken
            );
            return new RespondToProposalResultDto(
                dto,
                MutationApplied: false,
                "Proposal dismissed."
            );
        }

        var summary = await ApplyProposalMutationAsync(userId, proposal, cancellationToken);
        proposal.Status = CoachProposalStatus.Accepted;
        proposal.RespondedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        var acceptedDto = MapProposalDto(proposal);
        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.ProposalUpdated,
            acceptedDto,
            cancellationToken
        );
        return new RespondToProposalResultDto(acceptedDto, MutationApplied: true, summary);
    }

    public async Task<IReadOnlyList<CoachConversationDto>> GetConversationsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var rows = await dbContext
            .CoachConversations.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.ModifiedAt)
            .Select(c => new CoachConversationDto(
                c.Id,
                c.Title,
                c.CreatedAt,
                c.ModifiedAt,
                c.Messages.Count
            ))
            .ToListAsync(cancellationToken);

        return rows;
    }

    public async Task<CoachConversationDto> CreateConversationAsync(
        Guid userId,
        CreateConversationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = string.IsNullOrWhiteSpace(request.Title)
            ? $"Coaching Session · {DateTimeOffset.UtcNow:MMM d}"
            : request.Title.Trim();

        var conv = new CoachConversation { UserId = userId, Title = title };
        dbContext.CoachConversations.Add(conv);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new CoachConversationDto(conv.Id, conv.Title, conv.CreatedAt, conv.ModifiedAt, 0);
    }

    public async Task<IReadOnlyList<CoachMessageDto>?> GetMessagesAsync(
        Guid userId,
        Guid conversationId,
        CancellationToken cancellationToken = default
    )
    {
        var conv = await dbContext
            .CoachConversations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
        if (conv is null)
        {
            return null;
        }

        if (conv.UserId != userId)
        {
            throw new ForbiddenException("Cannot access another user's conversation.");
        }

        var messages = await dbContext
            .CoachMessages.AsNoTracking()
            .Include(m => m.Proposals)
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        return messages.Select(MapMessageDto).ToList();
    }

    public async Task<SendCoachMessageResponseDto?> SendMessageAsync(
        Guid userId,
        Guid conversationId,
        SendCoachMessageRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Content))
        {
            throw new DomainValidationException("Message cannot be empty.", "Empty message");
        }

        var conv = await dbContext.CoachConversations.FirstOrDefaultAsync(
            c => c.Id == conversationId,
            cancellationToken
        );
        if (conv is null)
        {
            return null;
        }

        if (conv.UserId != userId)
        {
            throw new ForbiddenException("Cannot post to another user's conversation.");
        }

        var userMessage = new CoachMessage
        {
            UserId = userId,
            ConversationId = conversationId,
            Role = "user",
            Content = request.Content.Trim(),
            UsedFallback = false,
        };
        dbContext.CoachMessages.Add(userMessage);

        if (conv.Title.StartsWith("Coaching Session", StringComparison.Ordinal))
        {
            var snippet = request.Content.Trim();
            conv.Title = snippet.Length > 52 ? $"{snippet[..49]}..." : snippet;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var localToday = CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);
        var config = prefs.AiEnabled
            ? await llmSettingsService.ResolveWorkflowConfigAsync(
                CoachLlmWorkflow.Fast,
                cancellationToken
            )
            : null;

        string replyContent;
        bool usedFallback;
        var proposalsToCreate = new List<AiProposalOutput>();

        if (!prefs.AiEnabled || config is null)
        {
            (replyContent, proposalsToCreate) = await BuildDeterministicChatReplyAsync(
                userId,
                prefs,
                localToday,
                request.Content.Trim(),
                cancellationToken
            );
            usedFallback = true;
        }
        else
        {
            try
            {
                (replyContent, proposalsToCreate) = await RunLlmChatReplyAsync(
                    userId,
                    conversationId,
                    prefs,
                    config,
                    localToday,
                    request.Content.Trim(),
                    cancellationToken
                );
                usedFallback = false;
            }
            catch (LlmHostUnavailableException)
            {
                (replyContent, proposalsToCreate) = await BuildDeterministicChatReplyAsync(
                    userId,
                    prefs,
                    localToday,
                    request.Content.Trim(),
                    cancellationToken
                );
                usedFallback = true;
            }
        }

        var assistantMessage = new CoachMessage
        {
            UserId = userId,
            ConversationId = conversationId,
            Role = "assistant",
            Content = replyContent,
            UsedFallback = usedFallback,
        };
        dbContext.CoachMessages.Add(assistantMessage);
        await dbContext.SaveChangesAsync(cancellationToken);

        var createdProposals = await PersistValidatedProposalsAsync(
            userId,
            proposalsToCreate,
            sourceBriefId: null,
            sourceMessageId: assistantMessage.Id,
            cancellationToken
        );

        assistantMessage.Proposals = createdProposals;
        return new SendCoachMessageResponseDto(
            MapMessageDto(userMessage),
            MapMessageDto(assistantMessage)
        );
    }

    public async Task<bool> DeleteConversationAsync(
        Guid userId,
        Guid conversationId,
        CancellationToken cancellationToken = default
    )
    {
        var conv = await dbContext.CoachConversations.FirstOrDefaultAsync(
            c => c.Id == conversationId,
            cancellationToken
        );
        if (conv is null)
        {
            return false;
        }

        if (conv.UserId != userId)
        {
            throw new ForbiddenException("Cannot delete another user's conversation.");
        }

        var messageIds = await dbContext
            .CoachMessages.Where(m => m.ConversationId == conversationId)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        if (messageIds.Count > 0)
        {
            var linkedProposals = await dbContext
                .CoachProposals.Where(p =>
                    p.SourceMessageId.HasValue && messageIds.Contains(p.SourceMessageId.Value)
                )
                .ToListAsync(cancellationToken);
            foreach (var p in linkedProposals)
            {
                p.SourceMessageId = null;
            }
        }

        dbContext.CoachConversations.Remove(conv);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<ScheduleAdviceResponseDto> GetScheduleAdviceAsync(
        Guid userId,
        ScheduleAdviceRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var localToday = CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);
        var startDate = request.StartDate ?? localToday;
        var days = Math.Clamp(request.Days, 1, 7);

        var schedule = await scheduleService.GetScheduleAsync(
            userId,
            startDate,
            days,
            cancellationToken
        );
        var config = prefs.AiEnabled
            ? await llmSettingsService.ResolveWorkflowConfigAsync(
                CoachLlmWorkflow.Fast,
                cancellationToken
            )
            : null;

        if (!prefs.AiEnabled || config is null)
        {
            return await BuildDeterministicScheduleAdviceAsync(
                userId,
                prefs,
                schedule,
                cancellationToken
            );
        }

        try
        {
            var contextJson = JsonSerializer.Serialize(
                new
                {
                    prefs.TimeZoneId,
                    prefs.EnergyPeakWindow,
                    prefs.ActiveDayStartLocal,
                    prefs.ActiveDayEndLocal,
                    schedule.StartDate,
                    schedule.EndDate,
                    ExternalBusyEvents = schedule
                        .ExternalEvents.Take(20)
                        .Select(e => new
                        {
                            e.Title,
                            e.StartUtc,
                            e.EndUtc,
                            e.SourceLabel,
                        }),
                    ScheduledBlocks = schedule
                        .Blocks.Take(20)
                        .Select(b => new
                        {
                            b.Id,
                            b.HabitId,
                            b.Title,
                            b.LocalDate,
                            b.StartUtc,
                            b.EndUtc,
                            b.HasConflict,
                            b.ConflictReason,
                        }),
                    schedule.UnplacedItems,
                },
                JsonOptions
            );

            var systemPrompt = CoachPromptBuilder.BuildBaseSystemPrompt(
                prefs.PersonaPreset,
                prefs.PersonalContextNote,
                "Analyze the upcoming schedule, calendar events, energy peak, and any conflicted or unplaced items. "
                    + "Respond strictly as JSON matching: { \"summary\": \"string\", \"suggestions\": [\"string\"], \"proposals\": [{ \"type\": \"RescheduleBlock\"|\"SetMinimumViable\", \"title\": \"string\", \"rationale\": \"string\", \"blockId\": \"guid?\", \"habitId\": \"guid?\", \"resolutionAction\": \"MoveToNextOpenSlot\"|\"SwitchToMinimumViable\"|null, \"minimumViableTitle\": \"string?\" }] }"
            );

            var llmRes = await llmClient.SendChatAsync(
                config,
                [
                    new LlmChatMessage("system", systemPrompt),
                    new LlmChatMessage("user", contextJson),
                ],
                expectJson: true,
                cancellationToken: cancellationToken
            );

            var parsed = JsonSerializer.Deserialize<AiScheduleAdviceOutput>(
                CoachPromptBuilder.StripMarkdownCodeFences(llmRes.Content),
                JsonOptions
            );

            if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Summary))
            {
                var createdProposals = await PersistValidatedProposalsAsync(
                    userId,
                    parsed.Proposals ?? [],
                    sourceBriefId: null,
                    sourceMessageId: null,
                    cancellationToken
                );
                return new ScheduleAdviceResponseDto(
                    parsed.Summary.Trim(),
                    parsed.Suggestions?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? [],
                    UsedFallback: false,
                    Proposals: createdProposals.Select(MapProposalDto).ToList()
                );
            }
        }
        catch (LlmHostUnavailableException)
        {
            // Fall back cleanly below
        }
        catch (JsonException)
        {
            // Fall back cleanly below
        }

        return await BuildDeterministicScheduleAdviceAsync(
            userId,
            prefs,
            schedule,
            cancellationToken
        );
    }

    public async Task<SosPepTalkResponseDto> GetSosPepTalkAsync(
        Guid userId,
        SosPepTalkRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);

        HabitDto? habit = null;
        if (request.HabitId.HasValue)
        {
            habit = await habitService.GetHabitByIdAsync(
                userId,
                request.HabitId.Value,
                cancellationToken: cancellationToken
            );
        }

        var config = prefs.AiEnabled
            ? await llmSettingsService.ResolveWorkflowConfigAsync(
                CoachLlmWorkflow.Fast,
                cancellationToken
            )
            : null;

        if (!prefs.AiEnabled || config is null)
        {
            return CoachPromptBuilder.BuildFallbackSosPepTalk(
                prefs.PersonaPreset,
                habit?.Title,
                habit?.WhyStatement,
                habit?.IfThenPlan,
                request.CurrentUrgeNote
            );
        }

        try
        {
            var payload = JsonSerializer.Serialize(
                new
                {
                    HabitTitle = habit?.Title,
                    habit?.Kind,
                    habit?.WhyStatement,
                    habit?.IfThenPlan,
                    habit?.MinimumViableTitle,
                    CurrentStreak = habit?.Adherence.CurrentStreak,
                    UrgeNote = request.CurrentUrgeNote,
                },
                JsonOptions
            );

            var systemPrompt = CoachPromptBuilder.BuildBaseSystemPrompt(
                prefs.PersonaPreset,
                prefs.PersonalContextNote,
                "The user triggered SOS Urge/Rescue mode right now. Keep them grounded for the next 10 minutes. "
                    + "Respond strictly as JSON: { \"message\": \"2-3 concise sentences\", \"actionSteps\": [\"step 1\", \"step 2\", \"step 3\"] }"
            );

            var llmRes = await llmClient.SendChatAsync(
                config,
                [new LlmChatMessage("system", systemPrompt), new LlmChatMessage("user", payload)],
                expectJson: true,
                cancellationToken: cancellationToken
            );

            var parsed = JsonSerializer.Deserialize<AiSosOutput>(
                CoachPromptBuilder.StripMarkdownCodeFences(llmRes.Content),
                JsonOptions
            );
            if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Message))
            {
                return new SosPepTalkResponseDto(
                    parsed.Message.Trim(),
                    parsed.ActionSteps?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? [],
                    UsedFallback: false
                );
            }
        }
        catch (LlmHostUnavailableException)
        {
            // Fall through to instant fallback
        }
        catch (JsonException)
        {
            // Fall through to instant fallback
        }

        return CoachPromptBuilder.BuildFallbackSosPepTalk(
            prefs.PersonaPreset,
            habit?.Title,
            habit?.WhyStatement,
            habit?.IfThenPlan,
            request.CurrentUrgeNote
        );
    }

    public async Task<MorningMotivationResultDto> TrySendMorningMotivationAsync(
        Guid userId,
        DateOnly? localDate = null,
        bool isTest = false,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var effectiveDate = localDate ?? CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);

        if (!prefs.AiEnabled)
        {
            return new MorningMotivationResultDto(
                Sent: false,
                Title: null,
                Body: null,
                SkippedReason: "AI coaching is disabled in your preferences."
            );
        }

        var config =
            await llmSettingsService.ResolveWorkflowConfigAsync(
                CoachLlmWorkflow.Fast,
                cancellationToken
            )
            ?? await llmSettingsService.ResolveWorkflowConfigAsync(
                CoachLlmWorkflow.Reasoning,
                cancellationToken
            );

        if (config is null)
        {
            return new MorningMotivationResultDto(
                Sent: false,
                Title: null,
                Body: null,
                SkippedReason: "No local LLM workflow is configured yet."
            );
        }

        var cooldownKey = (userId, effectiveDate, config.BaseUrl);
        if (
            !isTest
            && MorningMotivationHostCooldown.TryGetValue(cooldownKey, out var retryAfter)
            && DateTimeOffset.UtcNow < retryAfter
        )
        {
            return new MorningMotivationResultDto(
                Sent: false,
                Title: null,
                Body: null,
                SkippedReason: "Local LLM host was recently unreachable."
            );
        }

        var todayPlan = await todayService.GetTodayPlanAsync(
            userId,
            effectiveDate,
            cancellationToken
        );
        var activePasses = await dbContext
            .VacationPasses.AsNoTracking()
            .Where(v =>
                v.UserId == userId && v.StartDate <= effectiveDate && v.EndDate >= effectiveDate
            )
            .Select(v => new
            {
                v.Title,
                v.StartDate,
                v.EndDate,
                v.AppliesToAllHabits,
            })
            .ToListAsync(cancellationToken);

        var hasAnyContext =
            todayPlan.Summary.TotalScheduledToday > 0
            || todayPlan.AnytimeHabits.Count > 0
            || todayPlan.ActiveGoals.Count > 0
            || todayPlan.UnscheduledActiveHabits.Count > 0
            || activePasses.Count > 0;

        if (!isTest && !hasAnyContext)
        {
            return new MorningMotivationResultDto(
                Sent: false,
                Title: null,
                Body: null,
                SkippedReason: "No active goals or habits yet."
            );
        }

        var todaySchedule = await scheduleService.GetScheduleAsync(
            userId,
            effectiveDate,
            1,
            cancellationToken
        );

        var scheduledTodayHabits = todayPlan
            .Routines.SelectMany(r => r.Habits)
            .Concat(todayPlan.StandaloneHabits)
            .Take(10)
            .Select(h => new
            {
                h.Title,
                h.Kind,
                h.MinimumViableTitle,
                h.Adherence.CurrentStreak,
                h.Adherence.Rolling30DayConsistency,
                h.Adherence.IsNeverMissTwiceActive,
            })
            .ToList();

        var contextJson = JsonSerializer.Serialize(
            new
            {
                LocalDate = effectiveDate,
                DayOfWeek = effectiveDate.DayOfWeek.ToString(),
                ScheduledHabitsToday = scheduledTodayHabits,
                NeverMissTwicePriorities = todayPlan
                    .NeverMissTwiceHabits.Select(h => h.Title)
                    .Take(5),
                ActiveGoals = todayPlan
                    .ActiveGoals.Take(5)
                    .Select(g => new
                    {
                        g.Title,
                        g.ProgressPercent,
                        g.WhyStatement,
                    }),
                DueMilestones = todayPlan
                    .DueMilestones.Take(5)
                    .Select(m => new
                    {
                        m.Title,
                        m.GoalTitle,
                        m.IsOverdue,
                    }),
                ScheduledBlocksToday = todaySchedule
                    .Blocks.Where(b => b.Status != ScheduledBlockStatus.Skipped)
                    .Take(8)
                    .Select(b => new
                    {
                        b.Title,
                        b.StartUtc,
                        b.EndUtc,
                    }),
                ActiveVacationPasses = activePasses,
            },
            JsonOptions
        );

        var systemPrompt = CoachPromptBuilder.BuildBaseSystemPrompt(
            prefs.PersonaPreset,
            prefs.PersonalContextNote,
            "Write a concise, personalized morning motivational notification to start the user's day based strictly on the provided JSON context. "
                + "Reference 1-2 real items (top streak, Never-Miss-Twice priority, goal why/milestone, scheduled focus, or active rest pass) without inventing facts. "
                + "Respond strictly as JSON: { \"title\": \"3-7 word morning headline\", \"body\": \"1-2 concise motivating sentences (max 220 chars)\" }"
        );

        LlmChatResult llmRes;
        try
        {
            llmRes = await llmClient.SendChatAsync(
                config,
                [
                    new LlmChatMessage("system", systemPrompt),
                    new LlmChatMessage("user", contextJson),
                ],
                expectJson: true,
                cancellationToken: cancellationToken
            );
        }
        catch (LlmHostUnavailableException ex)
        {
            if (!isTest)
            {
                MorningMotivationHostCooldown[cooldownKey] = DateTimeOffset.UtcNow.AddMinutes(30);
            }

            return new MorningMotivationResultDto(
                Sent: false,
                Title: null,
                Body: null,
                SkippedReason: $"Local LLM host unavailable: {ex.Message}"
            );
        }

        MorningMotivationHostCooldown.TryRemove(cooldownKey, out _);

        AiMorningMotivationOutput? parsed = null;
        try
        {
            parsed = JsonSerializer.Deserialize<AiMorningMotivationOutput>(
                CoachPromptBuilder.StripMarkdownCodeFences(llmRes.Content),
                JsonOptions
            );
        }
        catch (JsonException)
        {
            // Strictly skip if model output cannot be parsed into a message.
        }

        if (parsed is null || string.IsNullOrWhiteSpace(parsed.Body))
        {
            return new MorningMotivationResultDto(
                Sent: false,
                Title: null,
                Body: null,
                SkippedReason: "Local LLM returned an empty or malformed response."
            );
        }

        var rawTitle = string.IsNullOrWhiteSpace(parsed.Title)
            ? "Good morning from Coach"
            : parsed.Title.Trim();
        var title = rawTitle.Length <= 100 ? rawTitle : rawTitle[..100];
        var rawBody = parsed.Body.Trim();
        var body = rawBody.Length <= 300 ? rawBody : rawBody[..300];

        var sent = await notificationService.NotifyAsync(
            new CreateNotificationInput(
                UserId: userId,
                Type: NotificationType.General,
                Title: title,
                Body: body,
                ActionUrl: "/today",
                DeduplicationKey: isTest
                    ? null
                    : $"coach-morning-motivation-{userId:N}-{effectiveDate:yyyyMMdd}",
                BridgeToWebPush: true
            ),
            cancellationToken
        );

        if (!isTest)
        {
            var trackedPrefs = await dbContext.UserCoachPreferences.FirstOrDefaultAsync(
                p => p.UserId == userId,
                cancellationToken
            );
            if (trackedPrefs is not null)
            {
                trackedPrefs.LastMorningMotivationLocalDate = effectiveDate;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        return sent
            ? new MorningMotivationResultDto(
                Sent: true,
                Title: title,
                Body: body,
                SkippedReason: null
            )
            : new MorningMotivationResultDto(
                Sent: false,
                Title: null,
                Body: null,
                SkippedReason: "Morning notification was suppressed by notification settings or already sent today."
            );
    }

    private async Task<GoalArchitectDraftDto> RunLlmGoalArchitectAsync(
        Guid userId,
        UserCoachPreferencesDto prefs,
        EffectiveLlmProfileConfig config,
        GoalArchitectRequest request,
        DateOnly localToday,
        CancellationToken cancellationToken
    )
    {
        var existingHabits = (
            await habitService.GetHabitsAsync(
                userId,
                includeArchived: false,
                cancellationToken: cancellationToken
            )
        )
            .Where(h => h.AccessRole != ShareAccessRole.Viewer)
            .ToList();

        var contextPayload = JsonSerializer.Serialize(
            new
            {
                GoalPrompt = request.Prompt,
                LocalToday = localToday,
                ExistingHabitTitles = existingHabits.Select(h => h.Title).Take(15),
                prefs.EnergyPeakWindow,
            },
            JsonOptions
        );

        var systemPrompt = CoachPromptBuilder.BuildBaseSystemPrompt(
            prefs.PersonaPreset,
            prefs.PersonalContextNote,
            "Turn the user's goal prompt into a realistic, non-overwhelming starter plan of 2-4 milestones and 1-3 habits with Minimum Viable fallbacks, cues, and If-Then rescue plans. "
                + "Respond strictly as JSON: { \"goalTitle\": \"string\", \"description\": \"string\", \"whyStatement\": \"string\", \"targetOffsetDays\": 60, "
                + "\"milestones\": [{ \"title\": \"string\", \"targetOffsetDays\": 14 }], "
                + "\"habits\": [{ \"title\": \"string\", \"kind\": \"Build\"|\"QuitAvoid\"|\"Quantitative\", \"cadenceType\": \"Daily\"|\"SpecificWeekdays\"|\"TimesPerWeek\", \"timesPerWeekTarget\": 3, \"targetValue\": null, \"targetUnit\": null, \"minimumViableTitle\": \"string\", \"cueText\": \"string\", \"ifThenPlan\": \"string\", \"whyStatement\": \"string\", \"estimatedMinutes\": 20 }] }"
        );

        var llmRes = await llmClient.SendChatAsync(
            config,
            [
                new LlmChatMessage("system", systemPrompt),
                new LlmChatMessage("user", contextPayload),
            ],
            expectJson: true,
            cancellationToken: cancellationToken
        );

        var cleaned = CoachPromptBuilder.StripMarkdownCodeFences(llmRes.Content);
        AiGoalArchitectOutput? parsed = null;
        try
        {
            parsed = JsonSerializer.Deserialize<AiGoalArchitectOutput>(cleaned, JsonOptions);
        }
        catch (JsonException)
        {
            // Fall through to deterministic fallback if malformed JSON
        }

        if (parsed is null || string.IsNullOrWhiteSpace(parsed.GoalTitle))
        {
            return CoachPromptBuilder.BuildFallbackGoalArchitectDraft(
                request.Prompt,
                request.LifeAreaId,
                localToday,
                "Model returned an incomplete draft — populated deterministic scaffolding for review."
            );
        }

        var milestones =
            parsed
                .Milestones?.Where(m => !string.IsNullOrWhiteSpace(m.Title))
                .Select(
                    (m, idx) =>
                        new GoalArchitectDraftMilestoneDto(
                            m.Title!.Trim(),
                            Math.Clamp(m.TargetOffsetDays ?? ((idx + 1) * 14), 1, 730)
                        )
                )
                .Take(6)
                .ToList()
            ?? [];

        var habits =
            parsed
                .Habits?.Where(h => !string.IsNullOrWhiteSpace(h.Title))
                .Select(h =>
                {
                    var cadence = h.CadenceType ?? HabitCadenceType.Daily;
                    var mask = h.WeekdaysMask;
                    if (cadence == HabitCadenceType.SpecificWeekdays && (mask is null or <= 0))
                    {
                        mask = h.Title!.Contains("sunday", StringComparison.OrdinalIgnoreCase)
                            ? CoachWeekdayMask.Sunday
                            : CoachWeekdayMask.Weekdays;
                    }
                    return new GoalArchitectDraftHabitDto(
                        Title: h.Title!.Trim(),
                        Kind: h.Kind ?? HabitKind.Build,
                        CadenceType: cadence,
                        TimesPerWeekTarget: h.TimesPerWeekTarget,
                        TargetValue: h.TargetValue,
                        TargetUnit: h.TargetUnit,
                        MinimumViableTitle: string.IsNullOrWhiteSpace(h.MinimumViableTitle)
                            ? "5-minute starter rep"
                            : h.MinimumViableTitle.Trim(),
                        CueText: h.CueText?.Trim(),
                        IfThenPlan: h.IfThenPlan?.Trim(),
                        WhyStatement: h.WhyStatement?.Trim(),
                        EstimatedMinutes: Math.Clamp(h.EstimatedMinutes ?? 20, 5, 180),
                        WeekdaysMask: mask,
                        AutoScheduleEnabled: h.AutoScheduleEnabled ?? false
                    );
                })
                .Take(5)
                .ToList()
            ?? [];

        var offset = Math.Clamp(parsed.TargetOffsetDays ?? 60, 7, 730);
        return new GoalArchitectDraftDto(
            GoalTitle: parsed.GoalTitle.Trim(),
            Description: parsed.Description?.Trim() ?? request.Prompt.Trim(),
            WhyStatement: parsed.WhyStatement?.Trim() ?? "Stay consistent without burnout.",
            SuggestedTargetDate: localToday.AddDays(offset),
            LifeAreaId: request.LifeAreaId,
            Milestones: milestones,
            Habits: habits,
            UsedFallback: false,
            Notice: $"Drafted using {config.ModelName} — review and edit before saving."
        );
    }

    private async Task<WeeklyCoachingBriefDto> RunLlmWeeklyBriefAsync(
        Guid userId,
        UserCoachPreferencesDto prefs,
        EffectiveLlmProfileConfig config,
        DateOnly localToday,
        CancellationToken cancellationToken
    )
    {
        var weekStart = localToday.AddDays(-6);
        var habits = (
            await habitService.GetHabitsAsync(
                userId,
                includeArchived: false,
                referenceDate: localToday,
                cancellationToken: cancellationToken
            )
        )
            .Where(h => h.AccessRole != ShareAccessRole.Viewer)
            .ToList();
        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Where(l => l.UserId == userId && l.LocalDate >= weekStart && l.LocalDate <= localToday)
            .ToListAsync(cancellationToken);

        var snapshot = JsonSerializer.Serialize(
            new
            {
                WeekStartDate = weekStart,
                WeekEndDate = localToday,
                Habits = habits.Select(h => new
                {
                    h.Id,
                    h.Title,
                    h.Kind,
                    h.MinimumViableTitle,
                    h.Adherence.Rolling30DayConsistency,
                    h.Adherence.HabitStrength,
                    h.Adherence.CurrentStreak,
                    h.Adherence.IsNeverMissTwiceActive,
                }),
                WeeklyLogsCount = logs.Count,
                Slips = logs.Where(l => l.Status is HabitLogStatus.Slipped or HabitLogStatus.Missed)
                    .Select(l => new
                    {
                        l.HabitId,
                        l.LocalDate,
                        Tags = CoachServiceHelpers.DeserializeTags(l.SlipReasonTagsJson),
                        l.Note,
                    }),
            },
            JsonOptions
        );

        var systemPrompt = CoachPromptBuilder.BuildBaseSystemPrompt(
            prefs.PersonaPreset,
            prefs.PersonalContextNote,
            "Write a calm, insightful weekly coaching brief spotting concrete patterns, wins, and slip friction. "
                + "Optionally suggest 1-3 concrete 1-click proposals. Respond strictly as JSON: "
                + "{ \"summaryMarkdown\": \"string\", \"highlights\": [\"string\"], \"frictionInsights\": [\"string\"], "
                + "\"proposals\": [{ \"type\": \"UpdateHabitTarget\"|\"AdjustHabitWindow\"|\"SetMinimumViable\"|\"CreateHabit\"|\"RampTargetDown\"|\"RampTargetUp\", \"title\": \"string\", \"rationale\": \"string\", \"habitId\": \"guid?\", \"newTargetValue\": null, \"newEstimatedMinutes\": null, \"preferredWindowStartLocal\": \"08:00\", \"preferredWindowEndLocal\": \"10:00\", \"minimumViableTitle\": \"string?\", \"newHabitTitle\": \"string?\" }] }"
        );

        var llmRes = await llmClient.SendChatAsync(
            config,
            [new LlmChatMessage("system", systemPrompt), new LlmChatMessage("user", snapshot)],
            expectJson: true,
            cancellationToken: cancellationToken
        );

        AiWeeklyBriefOutput? parsed = null;
        try
        {
            parsed = JsonSerializer.Deserialize<AiWeeklyBriefOutput>(
                CoachPromptBuilder.StripMarkdownCodeFences(llmRes.Content),
                JsonOptions
            );
        }
        catch (JsonException)
        {
            // Handled below via deterministic fallback
        }

        if (parsed is null || string.IsNullOrWhiteSpace(parsed.SummaryMarkdown))
        {
            return await CreateFallbackWeeklyBriefAsync(
                userId,
                prefs,
                localToday,
                cancellationToken
            );
        }

        var brief = new WeeklyCoachingBrief
        {
            UserId = userId,
            WeekStartDate = weekStart,
            WeekEndDate = localToday,
            SummaryMarkdown = parsed.SummaryMarkdown.Trim(),
            HighlightsJson = JsonSerializer.Serialize(
                parsed.Highlights?.Where(s => !string.IsNullOrWhiteSpace(s)).Take(6).ToList() ?? [],
                JsonOptions
            ),
            FrictionInsightsJson = JsonSerializer.Serialize(
                parsed.FrictionInsights?.Where(s => !string.IsNullOrWhiteSpace(s)).Take(6).ToList()
                    ?? [],
                JsonOptions
            ),
            UsedFallback = false,
        };
        dbContext.WeeklyCoachingBriefs.Add(brief);
        await dbContext.SaveChangesAsync(cancellationToken);

        var proposals = await PersistValidatedProposalsAsync(
            userId,
            parsed.Proposals ?? [],
            sourceBriefId: brief.Id,
            sourceMessageId: null,
            cancellationToken
        );
        brief.Proposals = proposals;
        return MapBriefDto(brief);
    }

    private async Task<WeeklyCoachingBriefDto> CreateFallbackWeeklyBriefAsync(
        Guid userId,
        UserCoachPreferencesDto prefs,
        DateOnly localToday,
        CancellationToken cancellationToken
    )
    {
        var weekStart = localToday.AddDays(-6);
        var habits = (
            await habitService.GetHabitsAsync(
                userId,
                includeArchived: false,
                referenceDate: localToday,
                cancellationToken: cancellationToken
            )
        )
            .Where(h => h.AccessRole != ShareAccessRole.Viewer)
            .ToList();
        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Where(l => l.UserId == userId && l.LocalDate >= weekStart && l.LocalDate <= localToday)
            .ToListAsync(cancellationToken);

        var fullCount = logs.Count(l => l.Status == HabitLogStatus.Full);
        var minCount = logs.Count(l => l.Status == HabitLogStatus.MinimumViable);
        var slipLogs = logs.Where(l => l.Status is HabitLogStatus.Slipped or HabitLogStatus.Missed)
            .ToList();

        var topFriction = slipLogs
            .SelectMany(l => CoachServiceHelpers.DeserializeTags(l.SlipReasonTagsJson))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();

        var highlights = new List<string>
        {
            $"Completed {fullCount} full rep(s) and {minCount} Minimum Viable recovery rep(s) across {weekStart} to {localToday}.",
        };
        if (habits.Count > 0)
        {
            var topHabit = habits.OrderByDescending(h => h.Adherence.HabitStrength).First();
            if (
                topHabit.Adherence.HabitStrength > 0
                || topHabit.Adherence.Rolling30DayConsistency > 0
            )
            {
                highlights.Add(
                    $"Strongest momentum: '{topHabit.Title}' (Strength {topHabit.Adherence.HabitStrength:F0}, {topHabit.Adherence.Rolling30DayConsistency:F0}% 30d)."
                );
            }
            else
            {
                highlights.Add(
                    $"Tracking {habits.Count} active habit(s) — complete your first reps this week to establish baseline Habit Strength."
                );
            }
        }

        var insights = new List<string>();
        if (topFriction is not null)
        {
            insights.Add(
                $"Most frequent friction tag this week: {topFriction.Key} ({topFriction.Count()} time(s)). Consider shrinking or shifting those blocks."
            );
        }
        else if (slipLogs.Count > 0)
        {
            insights.Add(
                $"{slipLogs.Count} slip/miss log(s) this week — adding a slip reason tag helps Coach spot patterns."
            );
        }
        else
        {
            insights.Add(
                "Zero logged slips this week — keep Minimum Viable backups ready for busy days."
            );
        }

        var summary = prefs.PersonaPreset switch
        {
            CoachPersonaPreset.AnalyticalDataDriven =>
                $"Weekly Metrics ({weekStart} to {localToday}): {fullCount} full, {minCount} Minimum Viable, {slipLogs.Count} slips across {habits.Count} active habits.",
            CoachPersonaPreset.DirectToughLove =>
                $"Week in review ({weekStart} to {localToday}): {fullCount + minCount} kept commitments, {slipLogs.Count} slips. Tighten friction around your weakest window next week.",
            _ =>
                $"Week in review ({weekStart} to {localToday}): You kept {fullCount + minCount} session(s) moving forward (including {minCount} Minimum Viable save(s)). Protect consistency first.",
        };

        var brief = new WeeklyCoachingBrief
        {
            UserId = userId,
            WeekStartDate = weekStart,
            WeekEndDate = localToday,
            SummaryMarkdown = summary,
            HighlightsJson = JsonSerializer.Serialize(highlights, JsonOptions),
            FrictionInsightsJson = JsonSerializer.Serialize(insights, JsonOptions),
            UsedFallback = true,
        };
        dbContext.WeeklyCoachingBriefs.Add(brief);
        await dbContext.SaveChangesAsync(cancellationToken);

        var proposalList = new List<AiProposalOutput>();
        var strugglingHabit = habits
            .Where(h => string.IsNullOrWhiteSpace(h.MinimumViableTitle))
            .OrderBy(h => h.Adherence.Rolling30DayConsistency)
            .FirstOrDefault();
        if (strugglingHabit is not null)
        {
            proposalList.Add(
                new AiProposalOutput(
                    Type: CoachProposalType.SetMinimumViable.ToString(),
                    Title: $"Add 2-min Minimum Viable backup for '{strugglingHabit.Title}'",
                    Rationale: "Setting an explicit Minimum Viable version makes Never-Miss-Twice recovery effortless on low-energy days.",
                    HabitId: strugglingHabit.Id,
                    BlockId: null,
                    NewTargetValue: null,
                    NewEstimatedMinutes: null,
                    PreferredWindowStartLocal: null,
                    PreferredWindowEndLocal: null,
                    MinimumViableTitle: $"2-min starter for {strugglingHabit.Title}",
                    MinimumViableTarget: null,
                    NewHabitTitle: null,
                    NewHabitKind: null,
                    NewHabitCueText: null,
                    NewHabitIfThenPlan: null,
                    ResolutionAction: null
                )
            );
        }

        var proposals = await PersistValidatedProposalsAsync(
            userId,
            proposalList,
            sourceBriefId: brief.Id,
            sourceMessageId: null,
            cancellationToken
        );
        brief.Proposals = proposals;
        return MapBriefDto(brief);
    }

    private async Task<(string Reply, List<AiProposalOutput> Proposals)> RunLlmChatReplyAsync(
        Guid userId,
        Guid conversationId,
        UserCoachPreferencesDto prefs,
        EffectiveLlmProfileConfig config,
        DateOnly localToday,
        string userPrompt,
        CancellationToken cancellationToken
    )
    {
        var goals = await goalService.GetGoalsAsync(
            userId,
            GoalStatus.Active,
            cancellationToken: cancellationToken
        );
        var habits = (
            await habitService.GetHabitsAsync(
                userId,
                includeArchived: false,
                referenceDate: localToday,
                cancellationToken: cancellationToken
            )
        )
            .Where(h => h.AccessRole != ShareAccessRole.Viewer)
            .ToList();
        var recentHistory = await dbContext
            .CoachMessages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt)
            .Take(8)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        var groundedSnapshot = JsonSerializer.Serialize(
            new
            {
                LocalToday = localToday,
                ActiveGoals = goals
                    .Take(8)
                    .Select(g => new
                    {
                        g.Id,
                        g.Title,
                        g.ProgressPercent,
                        g.TargetDate,
                    }),
                ActiveHabits = habits
                    .Take(15)
                    .Select(h => new
                    {
                        h.Id,
                        h.Title,
                        h.Kind,
                        h.MinimumViableTitle,
                        h.Adherence.Rolling30DayConsistency,
                        h.Adherence.CurrentStreak,
                        h.Adherence.IsNeverMissTwiceActive,
                    }),
            },
            JsonOptions
        );

        var systemPrompt = CoachPromptBuilder.BuildBaseSystemPrompt(
            prefs.PersonaPreset,
            prefs.PersonalContextNote,
            $"Live user context JSON:\n{groundedSnapshot}\n\n"
                + "Answer the user's message directly and concisely. If suggesting a concrete change to an existing habit or creating a starter habit, attach it inside 'proposals' (NEVER mutate data silently). "
                + "Respond strictly as JSON: { \"reply\": \"string\", \"proposals\": [{ \"type\": \"UpdateHabitTarget\"|\"AdjustHabitWindow\"|\"SetMinimumViable\"|\"CreateHabit\", \"title\": \"string\", \"rationale\": \"string\", \"habitId\": \"guid?\", \"minimumViableTitle\": \"string?\", \"newTargetValue\": null, \"preferredWindowStartLocal\": \"HH:mm\", \"preferredWindowEndLocal\": \"HH:mm\", \"newHabitTitle\": \"string?\" }] }"
        );

        var chatMessages = new List<LlmChatMessage> { new("system", systemPrompt) };
        foreach (var h in recentHistory)
        {
            if (h.Role is "user" or "assistant")
            {
                chatMessages.Add(new LlmChatMessage(h.Role, h.Content));
            }
        }
        if (chatMessages.Count == 1 || chatMessages[^1].Content != userPrompt)
        {
            chatMessages.Add(new LlmChatMessage("user", userPrompt));
        }

        var llmRes = await llmClient.SendChatAsync(
            config,
            chatMessages,
            expectJson: true,
            cancellationToken: cancellationToken
        );

        var cleaned = CoachPromptBuilder.StripMarkdownCodeFences(llmRes.Content);
        try
        {
            var parsed = JsonSerializer.Deserialize<AiChatOutput>(cleaned, JsonOptions);
            if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Reply))
            {
                return (parsed.Reply.Trim(), parsed.Proposals ?? []);
            }
        }
        catch (JsonException)
        {
            // If model returned plain text rather than JSON despite expectJson, surface raw cleaned text safely with no silent mutations!
        }

        return (
            string.IsNullOrWhiteSpace(cleaned)
                ? "Let's focus on one small concrete step today."
                : cleaned,
            []
        );
    }

    private async Task<(
        string Reply,
        List<AiProposalOutput> Proposals
    )> BuildDeterministicChatReplyAsync(
        Guid userId,
        UserCoachPreferencesDto prefs,
        DateOnly localToday,
        string userPrompt,
        CancellationToken cancellationToken
    )
    {
        var todayPlan = await todayService.GetTodayPlanAsync(userId, localToday, cancellationToken);
        var nmt = todayPlan.NeverMissTwiceHabits.FirstOrDefault();
        var activeHabits = todayPlan
            .Routines.SelectMany(r => r.Habits)
            .Concat(todayPlan.StandaloneHabits)
            .Concat(todayPlan.UnscheduledActiveHabits)
            .DistinctBy(h => h.Id)
            .ToList();

        var prefix = prefs.PersonaPreset switch
        {
            CoachPersonaPreset.AnalyticalDataDriven =>
                $"Coach snapshot (deterministic mode): {todayPlan.Summary.CompletedFullToday + todayPlan.Summary.CompletedMinimumViableToday}/{todayPlan.Summary.TotalScheduledToday} completed today, {todayPlan.Summary.AverageConsistency30Day:F0}% 30d consistency.",
            CoachPersonaPreset.DirectToughLove =>
                "Local LLM host is offline/disabled right now, so here is the direct deterministic read:",
            _ => "Running in calm offline fallback mode right now — looking at your live data:",
        };

        var proposals = new List<AiProposalOutput>();
        var promptLower = userPrompt.ToLowerInvariant();

        if (
            promptLower.Contains("slip", StringComparison.Ordinal)
            || promptLower.Contains("trigger", StringComparison.Ordinal)
            || promptLower.Contains("friction", StringComparison.Ordinal)
        )
        {
            var monthStart = localToday.AddDays(-29);
            var slips = await dbContext
                .HabitLogs.AsNoTracking()
                .Include(l => l.Habit)
                .Where(l =>
                    l.UserId == userId
                    && l.LocalDate >= monthStart
                    && (l.Status == HabitLogStatus.Slipped || l.Status == HabitLogStatus.Missed)
                )
                .ToListAsync(cancellationToken);

            var topTag = slips
                .SelectMany(s => CoachServiceHelpers.DeserializeTags(s.SlipReasonTagsJson))
                .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault();

            var topSlipHabit = slips
                .GroupBy(s => s.HabitId)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault();

            var slipSummary =
                slips.Count == 0
                    ? $"{prefix} Zero logged slips or misses in the last 30 days across {activeHabits.Count} habit(s). Keep your Minimum Viable backups visible on low-energy days."
                    : $"{prefix} Found {slips.Count} slip/miss log(s) in the last 30 days"
                        + (
                            topTag is not null
                                ? $", led by '{topTag.Key}' ({topTag.Count()}x)."
                                : "."
                        );

            var candidateHabit =
                (
                    topSlipHabit is not null
                        ? activeHabits.FirstOrDefault(h => h.Id == topSlipHabit.Key)
                        : null
                )
                ?? activeHabits.FirstOrDefault(h =>
                    string.IsNullOrWhiteSpace(h.MinimumViableTitle)
                );

            if (
                candidateHabit is not null
                && string.IsNullOrWhiteSpace(candidateHabit.MinimumViableTitle)
            )
            {
                proposals.Add(
                    new AiProposalOutput(
                        Type: CoachProposalType.SetMinimumViable.ToString(),
                        Title: $"Add 2-min Minimum Viable backup for '{candidateHabit.Title}'",
                        Rationale: "Lower the floor during high-friction windows so slips don't compound.",
                        HabitId: candidateHabit.Id,
                        BlockId: null,
                        NewTargetValue: null,
                        NewEstimatedMinutes: null,
                        PreferredWindowStartLocal: null,
                        PreferredWindowEndLocal: null,
                        MinimumViableTitle: $"2-min {candidateHabit.Title}",
                        MinimumViableTarget: null,
                        NewHabitTitle: null,
                        NewHabitKind: null,
                        NewHabitCueText: null,
                        NewHabitIfThenPlan: null,
                        ResolutionAction: null
                    )
                );
            }

            return (slipSummary, proposals);
        }

        if (
            promptLower.Contains("meeting", StringComparison.Ordinal)
            || promptLower.Contains("schedule", StringComparison.Ordinal)
            || promptLower.Contains("calendar", StringComparison.Ordinal)
            || promptLower.Contains("overload", StringComparison.Ordinal)
        )
        {
            var todaySchedule = await scheduleService.GetScheduleAsync(
                userId,
                localToday,
                1,
                cancellationToken
            );
            var conflicted = todaySchedule.Blocks.FirstOrDefault(b => b.HasConflict);
            if (conflicted is not null)
            {
                proposals.Add(
                    new AiProposalOutput(
                        Type: CoachProposalType.RescheduleBlock.ToString(),
                        Title: $"Move '{conflicted.Title}' to next open slot",
                        Rationale: conflicted.ConflictReason
                            ?? "Overlaps a scheduled external event today.",
                        HabitId: conflicted.HabitId,
                        BlockId: conflicted.Id,
                        NewTargetValue: null,
                        NewEstimatedMinutes: null,
                        PreferredWindowStartLocal: null,
                        PreferredWindowEndLocal: null,
                        MinimumViableTitle: null,
                        MinimumViableTarget: null,
                        NewHabitTitle: null,
                        NewHabitKind: null,
                        NewHabitCueText: null,
                        NewHabitIfThenPlan: null,
                        ResolutionAction: ConflictResolutionAction.MoveToNextOpenSlot
                    )
                );

                return (
                    $"{prefix} You have {todaySchedule.ConflictCount} schedule conflict(s) alongside {todaySchedule.ExternalEvents.Count} calendar event(s) today. Accept the proposal below to move '{conflicted.Title}' into your next open window.",
                    proposals
                );
            }

            return (
                $"{prefix} Today shows {todaySchedule.Blocks.Count} Coach block(s) and {todaySchedule.ExternalEvents.Count} external calendar event(s) with 0 conflicts.",
                proposals
            );
        }

        if (
            promptLower.Contains("scale", StringComparison.Ordinal)
            || promptLower.Contains("minimum viable", StringComparison.Ordinal)
            || promptLower.Contains("hard", StringComparison.Ordinal)
            || promptLower.Contains("overwhelm", StringComparison.Ordinal)
        )
        {
            var targetHabit =
                nmt
                ?? activeHabits.FirstOrDefault(h =>
                    h.Adherence.TodayLog is null && string.IsNullOrWhiteSpace(h.MinimumViableTitle)
                )
                ?? activeHabits.FirstOrDefault(h => h.Adherence.TodayLog is null)
                ?? activeHabits.FirstOrDefault();

            if (targetHabit is not null)
            {
                if (string.IsNullOrWhiteSpace(targetHabit.MinimumViableTitle))
                {
                    proposals.Add(
                        new AiProposalOutput(
                            Type: CoachProposalType.SetMinimumViable.ToString(),
                            Title: $"Set Minimum Viable backup for '{targetHabit.Title}'",
                            Rationale: "Creates an explicit 2-minute floor so tough days don't break your chain.",
                            HabitId: targetHabit.Id,
                            BlockId: null,
                            NewTargetValue: null,
                            NewEstimatedMinutes: null,
                            PreferredWindowStartLocal: null,
                            PreferredWindowEndLocal: null,
                            MinimumViableTitle: $"2-min {targetHabit.Title}",
                            MinimumViableTarget: null,
                            NewHabitTitle: null,
                            NewHabitKind: null,
                            NewHabitCueText: null,
                            NewHabitIfThenPlan: null,
                            ResolutionAction: null
                        )
                    );
                }
                else if ((targetHabit.EstimatedMinutes ?? 20) > 10)
                {
                    var scaledMins = Math.Max(5, (targetHabit.EstimatedMinutes ?? 20) / 2);
                    proposals.Add(
                        new AiProposalOutput(
                            Type: CoachProposalType.UpdateHabitTarget.ToString(),
                            Title: $"Temporarily trim '{targetHabit.Title}' to {scaledMins} min",
                            Rationale: "Scaling duration down protects consistency on overloaded weeks.",
                            HabitId: targetHabit.Id,
                            BlockId: null,
                            NewTargetValue: null,
                            NewEstimatedMinutes: scaledMins,
                            PreferredWindowStartLocal: null,
                            PreferredWindowEndLocal: null,
                            MinimumViableTitle: null,
                            MinimumViableTarget: null,
                            NewHabitTitle: null,
                            NewHabitKind: null,
                            NewHabitCueText: null,
                            NewHabitIfThenPlan: null,
                            ResolutionAction: null
                        )
                    );
                }

                return (
                    $"{prefix} Focus on protecting '{targetHabit.Title}' with its Minimum Viable version ({targetHabit.MinimumViableTitle ?? "a 2-minute starter rep"}) so today's chain stays unbroken.",
                    proposals
                );
            }
        }

        var body = nmt is not null
            ? $"{prefix} Protect your Never-Miss-Twice priority '{nmt.Title}' today"
                + (
                    string.IsNullOrWhiteSpace(nmt.MinimumViableTitle)
                        ? " with a brief Minimum Viable session."
                        : $" using its Minimum Viable backup: \"{nmt.MinimumViableTitle}\"."
                )
            : $"{prefix} You have {todayPlan.Summary.RemainingToday} remaining item(s) scheduled today and {todayPlan.DueMilestones.Count} due goal milestone(s). Pick one low-friction step next.";

        return (body, proposals);
    }

    private async Task<ScheduleAdviceResponseDto> BuildDeterministicScheduleAdviceAsync(
        Guid userId,
        UserCoachPreferencesDto prefs,
        DayScheduleDto schedule,
        CancellationToken cancellationToken
    )
    {
        var suggestions = new List<string>();
        var proposalInputs = new List<AiProposalOutput>();

        var conflicted = schedule.Blocks.Where(b => b.HasConflict).ToList();
        if (conflicted.Count > 0)
        {
            suggestions.Add(
                $"{conflicted.Count} block(s) overlap calendar events — use Move to Open Slot or Minimum Viable rescue."
            );
            var first = conflicted[0];
            proposalInputs.Add(
                new AiProposalOutput(
                    Type: CoachProposalType.RescheduleBlock.ToString(),
                    Title: $"Move conflicted block '{first.Title}' to next open slot",
                    Rationale: first.ConflictReason ?? "Overlaps an external busy calendar event.",
                    HabitId: first.HabitId,
                    BlockId: first.Id,
                    NewTargetValue: null,
                    NewEstimatedMinutes: null,
                    PreferredWindowStartLocal: null,
                    PreferredWindowEndLocal: null,
                    MinimumViableTitle: null,
                    MinimumViableTarget: null,
                    NewHabitTitle: null,
                    NewHabitKind: null,
                    NewHabitCueText: null,
                    NewHabitIfThenPlan: null,
                    ResolutionAction: ConflictResolutionAction.MoveToNextOpenSlot
                )
            );
        }

        if (schedule.UnplacedItems.Count > 0)
        {
            suggestions.Add(
                $"{schedule.UnplacedItems.Count} habit(s)/milestone(s) could not fit inside your {prefs.ActiveDayStartLocal}–{prefs.ActiveDayEndLocal} window; consider shrinking duration or toggling Minimum Viable."
            );
        }

        if (suggestions.Count == 0)
        {
            suggestions.Add(
                $"Your {prefs.EnergyPeakWindow} peak energy window aligns cleanly with {schedule.Blocks.Count} planned block(s) and zero conflicts."
            );
        }

        var proposals = await PersistValidatedProposalsAsync(
            userId,
            proposalInputs,
            sourceBriefId: null,
            sourceMessageId: null,
            cancellationToken
        );

        return new ScheduleAdviceResponseDto(
            Summary: conflicted.Count > 0
                ? $"Detected {conflicted.Count} schedule conflict(s) across {schedule.StartDate}–{schedule.EndDate}."
                : $"Schedule looks clear across {schedule.StartDate}–{schedule.EndDate} ({schedule.Blocks.Count} block(s), {schedule.ExternalEvents.Count} busy event(s)).",
            Suggestions: suggestions,
            UsedFallback: true,
            Proposals: proposals.Select(MapProposalDto).ToList()
        );
    }

    private async Task<List<CoachProposal>> PersistValidatedProposalsAsync(
        Guid userId,
        IReadOnlyList<AiProposalOutput> inputs,
        Guid? sourceBriefId,
        Guid? sourceMessageId,
        CancellationToken cancellationToken
    )
    {
        if (inputs.Count == 0)
        {
            return [];
        }

        var userHabitIds = await dbContext
            .Habits.AsNoTracking()
            .Where(h => h.UserId == userId)
            .Select(h => h.Id)
            .ToHashSetAsync(cancellationToken);

        var userBlockIds = await dbContext
            .ScheduledBlocks.AsNoTracking()
            .Where(b => b.UserId == userId)
            .Select(b => b.Id)
            .ToHashSetAsync(cancellationToken);

        var entities = new List<CoachProposal>();
        foreach (var item in inputs.Take(5))
        {
            if (string.IsNullOrWhiteSpace(item.Title))
            {
                continue;
            }

            if (!Enum.TryParse<CoachProposalType>(item.Type, ignoreCase: true, out var parsedType))
            {
                continue;
            }

            Guid? validHabitId =
                item.HabitId.HasValue && userHabitIds.Contains(item.HabitId.Value)
                    ? item.HabitId
                    : null;
            Guid? validBlockId =
                item.BlockId.HasValue && userBlockIds.Contains(item.BlockId.Value)
                    ? item.BlockId
                    : null;

            if (
                parsedType
                    is CoachProposalType.UpdateHabitTarget
                        or CoachProposalType.AdjustHabitWindow
                        or CoachProposalType.SetMinimumViable
                        or CoachProposalType.RampTargetUp
                        or CoachProposalType.RampTargetDown
                && !validHabitId.HasValue
            )
            {
                continue;
            }

            if (parsedType == CoachProposalType.RescheduleBlock && !validBlockId.HasValue)
            {
                continue;
            }

            var payload = new CoachProposalPayload(
                HabitId: validHabitId,
                BlockId: validBlockId,
                NewTargetValue: item.NewTargetValue,
                NewEstimatedMinutes: item.NewEstimatedMinutes,
                PreferredWindowStartLocal: item.PreferredWindowStartLocal,
                PreferredWindowEndLocal: item.PreferredWindowEndLocal,
                MinimumViableTitle: item.MinimumViableTitle,
                MinimumViableTarget: item.MinimumViableTarget,
                NewHabitTitle: item.NewHabitTitle,
                NewHabitKind: item.NewHabitKind,
                NewHabitCueText: item.NewHabitCueText,
                NewHabitIfThenPlan: item.NewHabitIfThenPlan,
                ResolutionAction: item.ResolutionAction
            );

            entities.Add(
                new CoachProposal
                {
                    UserId = userId,
                    Type = parsedType,
                    Status = CoachProposalStatus.Pending,
                    Title = item.Title.Trim()[..Math.Min(item.Title.Trim().Length, 200)],
                    Rationale = string.IsNullOrWhiteSpace(item.Rationale)
                        ? "Suggested by Coach."
                        : item.Rationale.Trim()[..Math.Min(item.Rationale.Trim().Length, 1500)],
                    PayloadJson = CoachPromptBuilder.SerializeProposalPayload(payload),
                    SourceBriefId = sourceBriefId,
                    SourceMessageId = sourceMessageId,
                }
            );
        }

        if (entities.Count > 0)
        {
            dbContext.CoachProposals.AddRange(entities);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return entities;
    }

    private async Task<string> ApplyProposalMutationAsync(
        Guid userId,
        CoachProposal proposal,
        CancellationToken cancellationToken
    )
    {
        var payload =
            JsonSerializer.Deserialize<CoachProposalPayload>(proposal.PayloadJson, JsonOptions)
            ?? new CoachProposalPayload();

        switch (proposal.Type)
        {
            case CoachProposalType.UpdateHabitTarget:
            case CoachProposalType.RampTargetUp:
            case CoachProposalType.RampTargetDown:
            {
                if (!payload.HabitId.HasValue)
                {
                    throw new DomainValidationException("Proposal is missing target HabitId.");
                }
                var habit =
                    await dbContext.Habits.FirstOrDefaultAsync(
                        h => h.Id == payload.HabitId.Value && h.UserId == userId,
                        cancellationToken
                    ) ?? throw new NotFoundException("Target habit no longer exists.");

                if (payload.NewTargetValue.HasValue)
                {
                    habit.TargetValue = Math.Max(0, payload.NewTargetValue.Value);
                }
                if (payload.NewEstimatedMinutes.HasValue)
                {
                    habit.EstimatedMinutes = Math.Clamp(payload.NewEstimatedMinutes.Value, 5, 480);
                }
                if (
                    proposal.Type
                    is CoachProposalType.RampTargetUp
                        or CoachProposalType.RampTargetDown
                )
                {
                    habit.LastRampEvaluatedDate = await preferencesService.GetUserLocalDateAsync(
                        userId,
                        cancellationToken: cancellationToken
                    );
                }

                await dbContext.SaveChangesAsync(cancellationToken);
                await realtimeNotifier.NotifyUserAsync(
                    userId,
                    CoachRealtimeEvents.HabitChanged,
                    new { habitId = habit.Id },
                    cancellationToken
                );
                return $"Updated '{habit.Title}' target parameters.";
            }

            case CoachProposalType.AdjustHabitWindow:
            {
                if (!payload.HabitId.HasValue)
                {
                    throw new DomainValidationException("Proposal is missing target HabitId.");
                }
                var habit =
                    await dbContext.Habits.FirstOrDefaultAsync(
                        h => h.Id == payload.HabitId.Value && h.UserId == userId,
                        cancellationToken
                    ) ?? throw new NotFoundException("Target habit no longer exists.");

                var normalizedStart = CoachServiceHelpers.NormalizeOptionalTime(
                    payload.PreferredWindowStartLocal,
                    nameof(payload.PreferredWindowStartLocal)
                );
                var normalizedEnd = CoachServiceHelpers.NormalizeOptionalTime(
                    payload.PreferredWindowEndLocal,
                    nameof(payload.PreferredWindowEndLocal)
                );
                habit.PreferredWindowStartLocal = normalizedStart;
                habit.PreferredWindowEndLocal = normalizedEnd;
                if (normalizedStart is not null)
                {
                    var existing = CoachServiceHelpers.ResolvePreferredWindows(habit);
                    var merged = new List<HabitPreferredWindowDto>
                    {
                        new(normalizedStart, normalizedEnd),
                    };
                    foreach (var w in existing)
                    {
                        if (
                            merged.Count < 6
                            && !merged.Any(m =>
                                m.StartLocal == w.StartLocal && m.EndLocal == w.EndLocal
                            )
                        )
                        {
                            merged.Add(w);
                        }
                    }
                    habit.PreferredWindowsJson = CoachServiceHelpers.SerializePreferredWindows(
                        merged
                    );
                }
                else
                {
                    habit.PreferredWindowsJson = null;
                }
                await dbContext.SaveChangesAsync(cancellationToken);
                await realtimeNotifier.NotifyUserAsync(
                    userId,
                    CoachRealtimeEvents.HabitChanged,
                    new { habitId = habit.Id },
                    cancellationToken
                );
                return $"Adjusted preferred window for '{habit.Title}'.";
            }

            case CoachProposalType.SetMinimumViable:
            {
                if (!payload.HabitId.HasValue)
                {
                    throw new DomainValidationException("Proposal is missing target HabitId.");
                }
                var habit =
                    await dbContext.Habits.FirstOrDefaultAsync(
                        h => h.Id == payload.HabitId.Value && h.UserId == userId,
                        cancellationToken
                    ) ?? throw new NotFoundException("Target habit no longer exists.");

                if (!string.IsNullOrWhiteSpace(payload.MinimumViableTitle))
                {
                    habit.MinimumViableTitle = payload.MinimumViableTitle.Trim();
                }
                if (payload.MinimumViableTarget.HasValue)
                {
                    habit.MinimumViableTarget = Math.Max(0, payload.MinimumViableTarget.Value);
                }
                await dbContext.SaveChangesAsync(cancellationToken);
                await realtimeNotifier.NotifyUserAsync(
                    userId,
                    CoachRealtimeEvents.HabitChanged,
                    new { habitId = habit.Id },
                    cancellationToken
                );
                return $"Updated Minimum Viable fallback for '{habit.Title}'.";
            }

            case CoachProposalType.CreateHabit:
            {
                var title = string.IsNullOrWhiteSpace(payload.NewHabitTitle)
                    ? proposal.Title
                    : payload.NewHabitTitle.Trim();
                var created = await habitService.CreateHabitAsync(
                    userId,
                    new UpsertHabitRequest(
                        Title: title,
                        Kind: payload.NewHabitKind ?? HabitKind.Build,
                        MinimumViableTitle: payload.MinimumViableTitle,
                        CueText: payload.NewHabitCueText,
                        IfThenPlan: payload.NewHabitIfThenPlan,
                        EstimatedMinutes: payload.NewEstimatedMinutes ?? 15
                    ),
                    cancellationToken
                );
                return $"Created habit '{created.Title}'.";
            }

            case CoachProposalType.RescheduleBlock:
            {
                if (!payload.BlockId.HasValue)
                {
                    throw new DomainValidationException("Proposal is missing BlockId.");
                }

                var action =
                    payload.ResolutionAction ?? ConflictResolutionAction.MoveToNextOpenSlot;
                var updated =
                    await scheduleService.ResolveConflictAsync(
                        userId,
                        payload.BlockId.Value,
                        new ResolveConflictRequest(
                            action,
                            payload.CustomStartUtc,
                            payload.CustomEndUtc
                        ),
                        cancellationToken
                    ) ?? throw new NotFoundException("Scheduled block no longer exists.");

                return $"Resolved schedule block '{updated.Title}' ({action}).";
            }

            default:
                throw new DomainValidationException($"Unsupported proposal type: {proposal.Type}");
        }
    }

    private static CoachAiJobDto MapJobDto(CoachAiJob j) =>
        new(
            j.Id,
            j.JobType,
            j.Status,
            j.Workflow,
            j.AttemptCount,
            j.NextRetryAt,
            j.LastError,
            j.ResultEntityId,
            j.ResultJson,
            j.CreatedAt,
            j.CompletedAt
        );

    private static CoachProposalDto MapProposalDto(CoachProposal p) =>
        new(
            p.Id,
            p.Type,
            p.Status,
            p.Title,
            p.Rationale,
            p.PayloadJson,
            p.SourceBriefId,
            p.SourceMessageId,
            p.CreatedAt,
            p.RespondedAt
        );

    private static WeeklyCoachingBriefDto MapBriefDto(WeeklyCoachingBrief b)
    {
        var highlights = DeserializeStringList(b.HighlightsJson);
        var insights = DeserializeStringList(b.FrictionInsightsJson);
        var proposals = b.Proposals.OrderBy(p => p.CreatedAt).Select(MapProposalDto).ToList();
        return new WeeklyCoachingBriefDto(
            b.Id,
            b.WeekStartDate,
            b.WeekEndDate,
            b.SummaryMarkdown,
            highlights,
            insights,
            b.UsedFallback,
            b.CreatedAt,
            proposals
        );
    }

    private static CoachMessageDto MapMessageDto(CoachMessage m) =>
        new(
            m.Id,
            m.ConversationId,
            m.Role,
            m.Content,
            m.UsedFallback,
            m.CreatedAt,
            m.Proposals.OrderBy(p => p.CreatedAt).Select(MapProposalDto).ToList()
        );

    private static IReadOnlyList<string> DeserializeStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
