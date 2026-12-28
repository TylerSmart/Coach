using System.ComponentModel.DataAnnotations;
using App.Core.Coach;
using App.Core.Scheduling;

namespace App.Core.Ai;

public sealed record CoachAiStatusDto(
    bool UserAiEnabled,
    bool FastWorkflowConfigured,
    bool ReasoningWorkflowConfigured,
    CoachPersonaPreset PersonaPreset,
    string? PersonalContextNote
);

public sealed record GoalArchitectRequest(
    [Required, MaxLength(1500)] string Prompt,
    Guid? LifeAreaId = null
);

public sealed record GoalArchitectDraftMilestoneDto(string Title, int TargetOffsetDays);

public sealed record GoalArchitectDraftHabitDto(
    string Title,
    HabitKind Kind,
    HabitCadenceType CadenceType,
    int? TimesPerWeekTarget,
    decimal? TargetValue,
    string? TargetUnit,
    string? MinimumViableTitle,
    string? CueText,
    string? IfThenPlan,
    string? WhyStatement,
    int EstimatedMinutes,
    int? WeekdaysMask = null,
    int? EveryNDaysInterval = null,
    int? RecurrenceInterval = null,
    int? RecurrenceDayOfMonth = null,
    int? RecurrenceMonthOfYear = null,
    RecurrenceMonthlyPattern? RecurrenceMonthlyPattern = null,
    RecurrenceMonthlyOrdinal? RecurrenceMonthlyOrdinal = null,
    RecurrenceMonthlyDayType? RecurrenceMonthlyDayType = null,
    bool AutoScheduleEnabled = false
);

public sealed record GoalArchitectDraftDto(
    string GoalTitle,
    string Description,
    string WhyStatement,
    DateOnly? SuggestedTargetDate,
    Guid? LifeAreaId,
    IReadOnlyList<GoalArchitectDraftMilestoneDto> Milestones,
    IReadOnlyList<GoalArchitectDraftHabitDto> Habits,
    bool UsedFallback,
    string? Notice
);

public sealed record CoachProposalPayload(
    Guid? HabitId = null,
    Guid? BlockId = null,
    decimal? NewTargetValue = null,
    int? NewEstimatedMinutes = null,
    string? PreferredWindowStartLocal = null,
    string? PreferredWindowEndLocal = null,
    string? MinimumViableTitle = null,
    decimal? MinimumViableTarget = null,
    string? NewHabitTitle = null,
    HabitKind? NewHabitKind = null,
    string? NewHabitCueText = null,
    string? NewHabitIfThenPlan = null,
    ConflictResolutionAction? ResolutionAction = null,
    DateTimeOffset? CustomStartUtc = null,
    DateTimeOffset? CustomEndUtc = null
);

public sealed record CoachProposalDto(
    Guid Id,
    CoachProposalType Type,
    CoachProposalStatus Status,
    string Title,
    string Rationale,
    string PayloadJson,
    Guid? SourceBriefId,
    Guid? SourceMessageId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RespondedAt
);

public sealed record RespondToProposalRequest(bool Accept);

public sealed record RespondToProposalResultDto(
    CoachProposalDto Proposal,
    bool MutationApplied,
    string Summary
);

public sealed record WeeklyCoachingBriefDto(
    Guid Id,
    DateOnly WeekStartDate,
    DateOnly WeekEndDate,
    string SummaryMarkdown,
    IReadOnlyList<string> Highlights,
    IReadOnlyList<string> FrictionInsights,
    bool UsedFallback,
    DateTimeOffset CreatedAt,
    IReadOnlyList<CoachProposalDto> Proposals
);

public sealed record CoachAiJobDto(
    Guid Id,
    CoachAiJobType JobType,
    CoachAiJobStatus Status,
    CoachLlmWorkflow Workflow,
    int AttemptCount,
    DateTimeOffset? NextRetryAt,
    string? LastError,
    Guid? ResultEntityId,
    string? ResultJson,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt
);

public sealed record CoachConversationDto(
    Guid Id,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    int MessageCount
);

public sealed record CoachMessageDto(
    Guid Id,
    Guid ConversationId,
    string Role,
    string Content,
    bool UsedFallback,
    DateTimeOffset CreatedAt,
    IReadOnlyList<CoachProposalDto> Proposals
);

public sealed record CreateConversationRequest([MaxLength(160)] string? Title = null);

public sealed record SendCoachMessageRequest([Required, MaxLength(4000)] string Content);

public sealed record SendCoachMessageResponseDto(
    CoachMessageDto UserMessage,
    CoachMessageDto AssistantMessage
);

public sealed record ScheduleAdviceRequest(DateOnly? StartDate = null, [Range(1, 7)] int Days = 1);

public sealed record ScheduleAdviceResponseDto(
    string Summary,
    IReadOnlyList<string> Suggestions,
    bool UsedFallback,
    IReadOnlyList<CoachProposalDto> Proposals
);

public sealed record SosPepTalkRequest(
    Guid? HabitId = null,
    [MaxLength(1000)] string? CurrentUrgeNote = null
);

public sealed record SosPepTalkResponseDto(
    string Message,
    IReadOnlyList<string> ActionSteps,
    bool UsedFallback
);

public sealed record MorningMotivationResultDto(
    bool Sent,
    string? Title,
    string? Body,
    string? SkippedReason
);

public interface ICoachAiService
{
    Task<CoachAiStatusDto> GetStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<CoachAiJobDto> EnqueueGoalArchitectAsync(
        Guid userId,
        GoalArchitectRequest request,
        CancellationToken cancellationToken = default
    );

    Task<CoachAiJobDto> EnqueueWeeklyBriefAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<bool> ProcessJobAsync(Guid jobId, CancellationToken cancellationToken = default);

    Task<int> ProcessDueJobsAsync(CancellationToken cancellationToken = default);

    Task<CoachAiJobDto?> GetJobAsync(
        Guid userId,
        Guid jobId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CoachAiJobDto>> ListJobsAsync(
        Guid userId,
        int limit = 20,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<WeeklyCoachingBriefDto>> GetWeeklyBriefsAsync(
        Guid userId,
        int limit = 12,
        CancellationToken cancellationToken = default
    );

    Task<WeeklyCoachingBriefDto?> GetLatestWeeklyBriefAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CoachProposalDto>> ListProposalsAsync(
        Guid userId,
        CoachProposalStatus? status = null,
        CancellationToken cancellationToken = default
    );

    Task<RespondToProposalResultDto?> RespondToProposalAsync(
        Guid userId,
        Guid proposalId,
        bool accept,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CoachConversationDto>> GetConversationsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<CoachConversationDto> CreateConversationAsync(
        Guid userId,
        CreateConversationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CoachMessageDto>?> GetMessagesAsync(
        Guid userId,
        Guid conversationId,
        CancellationToken cancellationToken = default
    );

    Task<SendCoachMessageResponseDto?> SendMessageAsync(
        Guid userId,
        Guid conversationId,
        SendCoachMessageRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteConversationAsync(
        Guid userId,
        Guid conversationId,
        CancellationToken cancellationToken = default
    );

    Task<ScheduleAdviceResponseDto> GetScheduleAdviceAsync(
        Guid userId,
        ScheduleAdviceRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SosPepTalkResponseDto> GetSosPepTalkAsync(
        Guid userId,
        SosPepTalkRequest request,
        CancellationToken cancellationToken = default
    );

    Task<MorningMotivationResultDto> TrySendMorningMotivationAsync(
        Guid userId,
        DateOnly? localDate = null,
        bool isTest = false,
        CancellationToken cancellationToken = default
    );
}
