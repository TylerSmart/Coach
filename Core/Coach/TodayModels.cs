using System.ComponentModel.DataAnnotations;

namespace App.Core.Coach;

public sealed record DailyCheckInDto(
    Guid? Id,
    DateOnly LocalDate,
    string? MorningIntention,
    int? MorningEnergyPulse,
    int? MorningMoodPulse,
    string? EveningReflection,
    int? EveningEnergyPulse,
    int? EveningMoodPulse,
    string? AiMorningBriefing,
    string? AiEveningBriefing,
    DateTimeOffset? ModifiedAt
);

public sealed record UpsertDailyCheckInRequest(
    DateOnly? LocalDate = null,
    [MaxLength(1500)] string? MorningIntention = null,
    [Range(1, 5)] int? MorningEnergyPulse = null,
    [Range(1, 5)] int? MorningMoodPulse = null,
    [MaxLength(2000)] string? EveningReflection = null,
    [Range(1, 5)] int? EveningEnergyPulse = null,
    [Range(1, 5)] int? EveningMoodPulse = null,
    [MaxLength(128)] string? ClientMutationId = null
);

public sealed record TodayMilestoneItemDto(
    Guid MilestoneId,
    Guid GoalId,
    string GoalTitle,
    string Title,
    DateOnly? DueDate,
    int? EstimatedMinutes,
    bool IsCompleted,
    bool IsOverdue
);

public sealed record TodayRoutineGroupDto(
    Guid RoutineStackId,
    string Name,
    string? Description,
    string? PreferredWindowStartLocal,
    string? PreferredWindowEndLocal,
    bool ScheduleAsSingleBlock,
    int TotalEstimatedMinutes,
    int CompletedCount,
    int TotalCount,
    IReadOnlyList<HabitDto> Habits
);

public sealed record TodaySummaryCountsDto(
    int TotalScheduledToday,
    int CompletedFullToday,
    int CompletedMinimumViableToday,
    int PlannedSkipsToday,
    int SlippedToday,
    int RemainingToday,
    int NeverMissTwiceCount,
    double AverageConsistency30Day
);

public sealed record TodayPlanDto(
    DateOnly LocalDate,
    string TimeZoneId,
    DailyCheckInDto CheckIn,
    TodaySummaryCountsDto Summary,
    IReadOnlyList<HabitDto> NeverMissTwiceHabits,
    IReadOnlyList<TodayRoutineGroupDto> Routines,
    IReadOnlyList<HabitDto> StandaloneHabits,
    IReadOnlyList<HabitDto> UnscheduledActiveHabits,
    IReadOnlyList<TodayMilestoneItemDto> DueMilestones,
    IReadOnlyList<HabitDto>? FollowingHabits = null
);

public sealed record SosRescueContextDto(
    Guid? HabitId,
    string HabitTitle,
    HabitKind? HabitKind,
    string? GoalTitle,
    string? WhyStatement,
    string? IfThenPlan,
    string? MinimumViableTitle,
    decimal? MinimumViableTarget,
    string? TargetUnit,
    int RecommendedPauseSeconds,
    int CurrentStreak,
    double Consistency30Day,
    bool IsNeverMissTwiceActive,
    string DeterministicGuidance
);

public sealed record OfflineCheckInMutationRequest(
    [Required, MaxLength(128)] string ClientMutationId,
    [Required, MaxLength(40)] string MutationType,
    Guid? HabitId = null,
    RecordHabitLogRequest? HabitLog = null,
    UpsertDailyCheckInRequest? DailyCheckIn = null
);

public sealed record OfflineSyncBatchRequest(
    [Required] IReadOnlyList<OfflineCheckInMutationRequest> Mutations
);

public sealed record OfflineSyncResultItemDto(
    string ClientMutationId,
    bool Succeeded,
    bool WasDuplicate,
    string? Error
);

public sealed record OfflineSyncBatchResponse(IReadOnlyList<OfflineSyncResultItemDto> Results);

public interface ITodayService
{
    Task<TodayPlanDto> GetTodayPlanAsync(
        Guid userId,
        DateOnly? localDate = null,
        CancellationToken cancellationToken = default
    );

    Task<DailyCheckInDto> UpsertDailyCheckInAsync(
        Guid userId,
        UpsertDailyCheckInRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SosRescueContextDto> GetSosRescueContextAsync(
        Guid userId,
        Guid? habitId = null,
        CancellationToken cancellationToken = default
    );

    Task<OfflineSyncBatchResponse> ProcessOfflineSyncBatchAsync(
        Guid userId,
        OfflineSyncBatchRequest request,
        CancellationToken cancellationToken = default
    );
}
