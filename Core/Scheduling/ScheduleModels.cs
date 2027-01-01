using System.ComponentModel.DataAnnotations;
using App.Core.Coach;

namespace App.Core.Scheduling;

public sealed record ScheduledBlockDto(
    Guid Id,
    Guid? HabitId,
    string? HabitTitle,
    Guid? RoutineStackId,
    string? RoutineStackName,
    Guid? GoalMilestoneId,
    string? GoalMilestoneTitle,
    string Title,
    string? Notes,
    DateOnly LocalDate,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    int DurationMinutes,
    int BufferMinutes,
    ScheduledBlockStatus Status,
    bool HasConflict,
    string? ConflictReason,
    string? ExternalGoogleEventId,
    bool IsMinimumViable,
    string? AiRationale,
    HabitCadenceType? HabitCadenceType = null,
    bool HasIgnoredConflicts = false,
    string? ExternalGoogleCalendarId = null,
    string? TargetCalendarName = null
);

public sealed record UnplacedScheduleItemDto(
    string ItemType,
    Guid ItemId,
    string Title,
    int EstimatedMinutes,
    string Reason
);

public sealed record DayScheduleDto(
    DateOnly StartDate,
    DateOnly EndDate,
    string TimeZoneId,
    IReadOnlyList<ExternalCalendarEventDto> ExternalEvents,
    IReadOnlyList<ScheduledBlockDto> Blocks,
    IReadOnlyList<UnplacedScheduleItemDto> UnplacedItems,
    int ConflictCount,
    int ProposedCount,
    string? EmptyProposalHint = null
);

public sealed record ProposeScheduleRequest(
    DateOnly? StartDate = null,
    [Range(1, 7)] int Days = 1,
    bool ReplaceExistingProposals = true,
    bool IncludeMilestones = true
);

public sealed record CreateOrUpdateBlockRequest(
    [Required, MaxLength(200)] string Title,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    Guid? HabitId = null,
    Guid? RoutineStackId = null,
    Guid? GoalMilestoneId = null,
    [Range(0, 60)] int BufferMinutes = 5,
    [MaxLength(1000)] string? Notes = null,
    bool IsMinimumViable = false
);

public sealed record ConfirmScheduleBlocksRequest(
    IReadOnlyList<Guid>? BlockIds = null,
    bool SyncToGoogleCalendar = true
);

public sealed record ResolveConflictRequest(
    ConflictResolutionAction Action,
    DateTimeOffset? CustomStartUtc = null,
    DateTimeOffset? CustomEndUtc = null
);

public sealed record AutoProposePassResultDto(
    int UsersEvaluated,
    int UsersProposed,
    int BlocksProposed,
    int NotificationsSent
);

public sealed record CompleteScheduledBlockRequest(
    bool AsMinimumViable = false,
    [MaxLength(1000)] string? Note = null
);

public sealed record RescheduleBlockRequest(
    RescheduleBlockScope Scope = RescheduleBlockScope.Auto,
    DateTimeOffset? CustomStartUtc = null,
    DateTimeOffset? CustomEndUtc = null,
    bool ShrinkToMinimumViable = false
);

public sealed record OverdueBlockReminderPassResultDto(
    int UsersEvaluated,
    int OverdueBlocksFound,
    int BlocksAutoReconciled,
    int RemindersSent
);

public interface IScheduleService
{
    Task<DayScheduleDto> GetScheduleAsync(
        Guid userId,
        DateOnly? startDate = null,
        int days = 1,
        CancellationToken cancellationToken = default
    );

    Task<DayScheduleDto> ProposeScheduleAsync(
        Guid userId,
        ProposeScheduleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AutoProposePassResultDto> RunDailyAutoProposePassAsync(
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    );

    Task<DayScheduleDto> ConfirmBlocksAsync(
        Guid userId,
        ConfirmScheduleBlocksRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledBlockDto> CreateBlockAsync(
        Guid userId,
        CreateOrUpdateBlockRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledBlockDto?> UpdateBlockAsync(
        Guid userId,
        Guid blockId,
        CreateOrUpdateBlockRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteBlockAsync(
        Guid userId,
        Guid blockId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ScheduledBlockDto>> ListConflictsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledBlockDto?> ResolveConflictAsync(
        Guid userId,
        Guid blockId,
        ResolveConflictRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledBlockDto?> RestoreIgnoredConflictsAsync(
        Guid userId,
        Guid blockId,
        CancellationToken cancellationToken = default
    );

    Task<int> RecalculateConflictsAsync(
        Guid userId,
        bool notifyUser = true,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledBlockDto?> CompleteBlockAsync(
        Guid userId,
        Guid blockId,
        CompleteScheduledBlockRequest? request = null,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledBlockDto?> RescheduleBlockAsync(
        Guid userId,
        Guid blockId,
        RescheduleBlockRequest request,
        CancellationToken cancellationToken = default
    );

    Task<OverdueBlockReminderPassResultDto> RunOverdueBlockReminderPassAsync(
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    );
}
