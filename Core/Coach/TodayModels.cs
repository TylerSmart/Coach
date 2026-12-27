using System.ComponentModel.DataAnnotations;

namespace App.Core.Coach;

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
    double AverageConsistency30Day,
    int TotalAnytimeHabits = 0,
    int CompletedAnytimeToday = 0
);

public sealed record TodayPlanDto(
    DateOnly LocalDate,
    string TimeZoneId,
    TodaySummaryCountsDto Summary,
    IReadOnlyList<HabitDto> NeverMissTwiceHabits,
    IReadOnlyList<TodayRoutineGroupDto> Routines,
    IReadOnlyList<HabitDto> StandaloneHabits,
    IReadOnlyList<HabitDto> AnytimeHabits,
    IReadOnlyList<HabitDto> UnscheduledActiveHabits,
    IReadOnlyList<TodayMilestoneItemDto> DueMilestones,
    IReadOnlyList<GoalDto> ActiveGoals,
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
    RecordHabitLogRequest? HabitLog = null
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
