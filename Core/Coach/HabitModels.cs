using System.ComponentModel.DataAnnotations;
using App.Core.Scheduling;

namespace App.Core.Coach;

public sealed record HabitLogDto(
    Guid Id,
    Guid HabitId,
    DateOnly LocalDate,
    HabitLogStatus Status,
    decimal? LoggedValue,
    int? DurationSeconds,
    IReadOnlyList<string> SlipReasonTags,
    string? Note,
    DateTimeOffset? CompletedAtUtc,
    string? ClientMutationId,
    DateTimeOffset ModifiedAt,
    Guid? LoggedByUserId = null,
    string? LoggedByUsername = null
);

public sealed record HabitAdherenceSnapshotDto(
    double Rolling30DayConsistency,
    double Rolling90DayConsistency,
    double HabitStrength,
    int CurrentStreak,
    int BestStreak,
    bool IsNeverMissTwiceActive,
    HabitLogStatus? LastRecordedStatus,
    DateOnly? LastCompletedDate,
    int WeeklyCompletedCount,
    int WeeklyTargetCount,
    bool IsScheduledToday,
    bool IsOnVacationToday,
    int TotalFullCount,
    int TotalMinimumViableCount,
    int TotalPlannedSkipCount,
    int TotalSlipCount,
    HabitLogDto? TodayLog
);

public sealed record HabitPreferredWindowDto(
    [Required, MaxLength(5)] string StartLocal,
    [MaxLength(5)] string? EndLocal = null
);

public sealed record HabitDto(
    Guid Id,
    Guid? GoalId,
    string? GoalTitle,
    Guid? LifeAreaId,
    string? LifeAreaName,
    string? LifeAreaIcon,
    string? LifeAreaColorToken,
    Guid? RoutineStackId,
    string? RoutineStackName,
    int? RoutineOrder,
    string Title,
    string? Description,
    HabitKind Kind,
    HabitCadenceType CadenceType,
    int? WeekdaysMask,
    int? TimesPerWeekTarget,
    int? EveryNDaysInterval,
    DateOnly StartDate,
    decimal? TargetValue,
    string? TargetUnit,
    string? MinimumViableTitle,
    decimal? MinimumViableTarget,
    decimal? MaxAllowedValue,
    bool AutoCleanMode,
    string? CueText,
    Guid? StackedAfterHabitId,
    string? StackedAfterHabitTitle,
    string? IfThenPlan,
    string? WhyStatement,
    string? PreferredWindowStartLocal,
    string? PreferredWindowEndLocal,
    IReadOnlyList<HabitPreferredWindowDto> PreferredWindows,
    int? EstimatedMinutes,
    int BufferMinutes,
    bool AutoScheduleEnabled,
    bool RampEnabled,
    decimal? RampStepDelta,
    int? RampIntervalWeeks,
    decimal? RampMaxTarget,
    bool IsMutedForPush,
    bool IsArchived,
    HabitAdherenceSnapshotDto Adherence,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    GoalCalendarScopeMode? CalendarConflictMode = null,
    IReadOnlyList<string>? ConflictCalendarIds = null,
    CalendarReminderMode? CalendarReminderMode = null,
    int? CalendarReminderMinutes = null,
    HabitSharingMode SharingMode = HabitSharingMode.Independent,
    ShareAccessRole AccessRole = ShareAccessRole.Owner,
    string? OwnerUsername = null,
    bool IsShared = false,
    int SharedMemberCount = 0,
    IReadOnlyList<SharedMemberDto>? SharedMembers = null,
    IReadOnlyList<HabitParticipantStatusDto>? ParticipantStatuses = null,
    int? RecurrenceInterval = null,
    int? RecurrenceDayOfMonth = null,
    int? RecurrenceMonthOfYear = null,
    RecurrenceMonthlyPattern? RecurrenceMonthlyPattern = null,
    RecurrenceMonthlyOrdinal? RecurrenceMonthlyOrdinal = null,
    RecurrenceMonthlyDayType? RecurrenceMonthlyDayType = null,
    string? TargetCalendarId = null,
    string? TargetCalendarName = null
);

public sealed record UpsertHabitRequest(
    [Required, MaxLength(200)] string Title,
    HabitKind Kind = HabitKind.Build,
    Guid? GoalId = null,
    Guid? LifeAreaId = null,
    Guid? RoutineStackId = null,
    [Range(0, 1000)] int? RoutineOrder = null,
    [MaxLength(1500)] string? Description = null,
    HabitCadenceType CadenceType = HabitCadenceType.Daily,
    [Range(0, 127)] int? WeekdaysMask = CoachWeekdayMask.AllDays,
    [Range(1, 7)] int? TimesPerWeekTarget = null,
    [Range(2, 365)] int? EveryNDaysInterval = null,
    DateOnly? StartDate = null,
    [Range(0, 1000000)] decimal? TargetValue = null,
    [MaxLength(40)] string? TargetUnit = null,
    [MaxLength(200)] string? MinimumViableTitle = null,
    [Range(0, 1000000)] decimal? MinimumViableTarget = null,
    [Range(0, 1000000)] decimal? MaxAllowedValue = null,
    bool AutoCleanMode = false,
    [MaxLength(250)] string? CueText = null,
    Guid? StackedAfterHabitId = null,
    [MaxLength(500)] string? IfThenPlan = null,
    [MaxLength(1000)] string? WhyStatement = null,
    [MaxLength(5)] string? PreferredWindowStartLocal = null,
    [MaxLength(5)] string? PreferredWindowEndLocal = null,
    [Range(5, 480)] int? EstimatedMinutes = 20,
    [Range(0, 60)] int? BufferMinutes = 5,
    bool AutoScheduleEnabled = false,
    bool RampEnabled = false,
    [Range(0.01, 100000)] decimal? RampStepDelta = null,
    [Range(1, 26)] int? RampIntervalWeeks = null,
    [Range(0.01, 1000000)] decimal? RampMaxTarget = null,
    bool IsMutedForPush = false,
    bool IsArchived = false,
    IReadOnlyList<HabitPreferredWindowDto>? PreferredWindows = null,
    GoalCalendarScopeMode? CalendarConflictMode = null,
    IReadOnlyList<string>? ConflictCalendarIds = null,
    CalendarReminderMode? CalendarReminderMode = null,
    [Range(0, 40320)] int? CalendarReminderMinutes = null,
    HabitSharingMode? SharingMode = null,
    [Range(1, 365)] int? RecurrenceInterval = null,
    [Range(1, 31)] int? RecurrenceDayOfMonth = null,
    [Range(1, 12)] int? RecurrenceMonthOfYear = null,
    RecurrenceMonthlyPattern? RecurrenceMonthlyPattern = null,
    RecurrenceMonthlyOrdinal? RecurrenceMonthlyOrdinal = null,
    RecurrenceMonthlyDayType? RecurrenceMonthlyDayType = null,
    [MaxLength(512)] string? TargetCalendarId = null
);

public sealed record RecordHabitLogRequest(
    DateOnly? LocalDate = null,
    HabitLogStatus? Status = null,
    [Range(0, 1000000)] decimal? LoggedValue = null,
    [Range(-1000000, 1000000)] decimal? IncrementBy = null,
    [Range(0, 86400)] int? DurationSeconds = null,
    IReadOnlyList<string>? SlipReasonTags = null,
    [MaxLength(1000)] string? Note = null,
    [MaxLength(128)] string? ClientMutationId = null
);

public sealed record VacationPassDto(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    bool AppliesToAllHabits,
    IReadOnlyList<Guid> HabitIds,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    int RemovedScheduledBlocksCount = 0
);

public sealed record UpsertVacationPassRequest(
    [Required, MaxLength(120)] string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    bool AppliesToAllHabits = true,
    IReadOnlyList<Guid>? HabitIds = null
);

public interface IHabitService
{
    Task<IReadOnlyList<HabitDto>> GetHabitsAsync(
        Guid userId,
        bool includeArchived = false,
        Guid? lifeAreaId = null,
        Guid? goalId = null,
        HabitKind? kind = null,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default
    );

    Task<HabitDto?> GetHabitByIdAsync(
        Guid userId,
        Guid habitId,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default
    );

    Task<HabitDto> CreateHabitAsync(
        Guid userId,
        UpsertHabitRequest request,
        CancellationToken cancellationToken = default
    );

    Task<HabitDto?> UpdateHabitAsync(
        Guid userId,
        Guid habitId,
        UpsertHabitRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteHabitAsync(
        Guid userId,
        Guid habitId,
        CancellationToken cancellationToken = default
    );

    Task<HabitLogDto> RecordLogAsync(
        Guid userId,
        Guid habitId,
        RecordHabitLogRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteLogAsync(
        Guid userId,
        Guid habitId,
        DateOnly localDate,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<HabitLogDto>> GetLogsAsync(
        Guid userId,
        Guid habitId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<VacationPassDto>> GetVacationPassesAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<VacationPassDto> CreateVacationPassAsync(
        Guid userId,
        UpsertVacationPassRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteVacationPassAsync(
        Guid userId,
        Guid passId,
        CancellationToken cancellationToken = default
    );
}
