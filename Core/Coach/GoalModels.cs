using System.ComponentModel.DataAnnotations;
using App.Core.Scheduling;

namespace App.Core.Coach;

public sealed record GoalMilestoneDto(
    Guid Id,
    Guid GoalId,
    string Title,
    string? Notes,
    DateOnly? DueDate,
    int? EstimatedMinutes,
    int SortOrder,
    bool IsCompleted,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record UpsertGoalMilestoneRequest(
    [Required, MaxLength(200)] string Title,
    [MaxLength(1500)] string? Notes = null,
    DateOnly? DueDate = null,
    [Range(5, 480)] int? EstimatedMinutes = null,
    [Range(0, 1000)] int SortOrder = 0,
    bool IsCompleted = false
);

public sealed record GoalLinkedHabitSummaryDto(
    Guid Id,
    string Title,
    HabitKind Kind,
    double Consistency30Day,
    double HabitStrength,
    int CurrentStreak
);

public sealed record GoalDto(
    Guid Id,
    Guid? LifeAreaId,
    string? LifeAreaName,
    string? LifeAreaIcon,
    string? LifeAreaColorToken,
    string Title,
    string? Description,
    string? WhyStatement,
    GoalStatus Status,
    DateOnly? TargetDate,
    decimal? TargetValue,
    string? TargetUnit,
    decimal? CurrentValue,
    int SortOrder,
    int TotalMilestoneCount,
    int CompletedMilestoneCount,
    double ProgressPercent,
    IReadOnlyList<GoalMilestoneDto> Milestones,
    IReadOnlyList<GoalLinkedHabitSummaryDto> LinkedHabits,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    GoalCalendarScopeMode CalendarConflictMode = GoalCalendarScopeMode.Default,
    IReadOnlyList<string>? ConflictCalendarIds = null,
    CalendarReminderMode CalendarReminderMode = CalendarReminderMode.Default,
    int? CalendarReminderMinutes = null,
    ShareAccessRole AccessRole = ShareAccessRole.Owner,
    string? OwnerUsername = null,
    bool IsShared = false,
    int SharedMemberCount = 0,
    IReadOnlyList<SharedMemberDto>? SharedMembers = null,
    string? TargetCalendarId = null,
    string? TargetCalendarName = null
);

public sealed record UpsertGoalRequest(
    [Required, MaxLength(200)] string Title,
    Guid? LifeAreaId = null,
    [MaxLength(2000)] string? Description = null,
    [MaxLength(1000)] string? WhyStatement = null,
    GoalStatus Status = GoalStatus.Active,
    DateOnly? TargetDate = null,
    [Range(0, 100000000)] decimal? TargetValue = null,
    [MaxLength(40)] string? TargetUnit = null,
    [Range(0, 100000000)] decimal? CurrentValue = null,
    [Range(0, 1000)] int SortOrder = 0,
    GoalCalendarScopeMode CalendarConflictMode = GoalCalendarScopeMode.Default,
    IReadOnlyList<string>? ConflictCalendarIds = null,
    CalendarReminderMode CalendarReminderMode = CalendarReminderMode.Default,
    [Range(0, 40320)] int? CalendarReminderMinutes = null,
    [MaxLength(512)] string? TargetCalendarId = null
);

public interface IGoalService
{
    Task<IReadOnlyList<GoalDto>> GetGoalsAsync(
        Guid userId,
        GoalStatus? status = null,
        Guid? lifeAreaId = null,
        bool includeArchived = false,
        CancellationToken cancellationToken = default
    );

    Task<GoalDto?> GetGoalByIdAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    );

    Task<GoalDto> CreateGoalAsync(
        Guid userId,
        UpsertGoalRequest request,
        CancellationToken cancellationToken = default
    );

    Task<GoalDto?> UpdateGoalAsync(
        Guid userId,
        Guid goalId,
        UpsertGoalRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteGoalAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default
    );

    Task<GoalMilestoneDto> CreateMilestoneAsync(
        Guid userId,
        Guid goalId,
        UpsertGoalMilestoneRequest request,
        CancellationToken cancellationToken = default
    );

    Task<GoalMilestoneDto?> UpdateMilestoneAsync(
        Guid userId,
        Guid goalId,
        Guid milestoneId,
        UpsertGoalMilestoneRequest request,
        CancellationToken cancellationToken = default
    );

    Task<GoalMilestoneDto?> ToggleMilestoneAsync(
        Guid userId,
        Guid milestoneId,
        bool? isCompleted = null,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteMilestoneAsync(
        Guid userId,
        Guid goalId,
        Guid milestoneId,
        CancellationToken cancellationToken = default
    );
}
