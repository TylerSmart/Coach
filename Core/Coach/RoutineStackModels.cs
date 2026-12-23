using System.ComponentModel.DataAnnotations;

namespace App.Core.Coach;

public sealed record RoutineStackHabitItemDto(
    Guid HabitId,
    string Title,
    HabitKind Kind,
    int RoutineOrder,
    int EstimatedMinutes,
    string? MinimumViableTitle,
    string? CueText
);

public sealed record RoutineStackDto(
    Guid Id,
    string Name,
    string? Description,
    string? PreferredWindowStartLocal,
    string? PreferredWindowEndLocal,
    bool ScheduleAsSingleBlock,
    bool IsArchived,
    int SortOrder,
    int TotalEstimatedMinutes,
    IReadOnlyList<RoutineStackHabitItemDto> Habits,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record UpsertRoutineStackRequest(
    [Required, MaxLength(120)] string Name,
    [MaxLength(1000)] string? Description = null,
    [MaxLength(5)] string? PreferredWindowStartLocal = null,
    [MaxLength(5)] string? PreferredWindowEndLocal = null,
    bool ScheduleAsSingleBlock = true,
    bool IsArchived = false,
    [Range(0, 1000)] int SortOrder = 0,
    IReadOnlyList<Guid>? OrderedHabitIds = null
);

public interface IRoutineStackService
{
    Task<IReadOnlyList<RoutineStackDto>> GetAllAsync(
        Guid userId,
        bool includeArchived = false,
        CancellationToken cancellationToken = default
    );

    Task<RoutineStackDto?> GetByIdAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<RoutineStackDto> CreateAsync(
        Guid userId,
        UpsertRoutineStackRequest request,
        CancellationToken cancellationToken = default
    );

    Task<RoutineStackDto?> UpdateAsync(
        Guid userId,
        Guid id,
        UpsertRoutineStackRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken cancellationToken = default);
}
