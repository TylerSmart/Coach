using System.ComponentModel.DataAnnotations;

namespace App.Core.Coach;

public sealed record LifeAreaDto(
    Guid Id,
    string Name,
    string IconName,
    string ColorToken,
    int SortOrder,
    bool IsArchived,
    int ActiveGoalCount,
    int ActiveHabitCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record UpsertLifeAreaRequest(
    [Required, MaxLength(80)] string Name,
    [MaxLength(60)] string IconName = "category",
    [MaxLength(40)] string ColorToken = "primary",
    [Range(0, 1000)] int SortOrder = 0,
    bool IsArchived = false
);

public interface ILifeAreaService
{
    Task EnsureDefaultsSeededAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LifeAreaDto>> GetAllAsync(
        Guid userId,
        bool includeArchived = false,
        CancellationToken cancellationToken = default
    );

    Task<LifeAreaDto> CreateAsync(
        Guid userId,
        UpsertLifeAreaRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LifeAreaDto?> UpdateAsync(
        Guid userId,
        Guid id,
        UpsertLifeAreaRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken cancellationToken = default);
}
