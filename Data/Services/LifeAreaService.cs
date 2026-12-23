using System.Collections.Concurrent;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class LifeAreaService(AppDbContext dbContext) : ILifeAreaService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> UserSeedLocks = new();

    private static readonly (string Name, string Icon, string Color, int Sort)[] Defaults =
    [
        ("Health & Fitness", "directions_run", "chart-3", 1),
        ("Career & Focus", "work", "chart-1", 2),
        ("Learning", "menu_book", "chart-2", 3),
        ("Mindfulness", "self_improvement", "primary", 4),
        ("Personal & Home", "home", "chart-4", 5),
        ("Finance", "savings", "tertiary", 6),
    ];

    public async Task EnsureDefaultsSeededAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var hasAnyFast = await dbContext
            .LifeAreas.AsNoTracking()
            .AnyAsync(a => a.UserId == userId, cancellationToken);
        if (hasAnyFast)
        {
            return;
        }

        var userLock = UserSeedLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await userLock.WaitAsync(cancellationToken);
        try
        {
            var hasAny = await dbContext
                .LifeAreas.AsNoTracking()
                .AnyAsync(a => a.UserId == userId, cancellationToken);
            if (hasAny)
            {
                return;
            }

            foreach (var (name, icon, color, sort) in Defaults)
            {
                dbContext.LifeAreas.Add(
                    new LifeArea
                    {
                        Id = Guid.NewGuid(),
                        UserId = userId,
                        Name = name,
                        IconName = icon,
                        ColorToken = color,
                        SortOrder = sort,
                        IsArchived = false,
                    }
                );
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            userLock.Release();
        }
    }

    public async Task<IReadOnlyList<LifeAreaDto>> GetAllAsync(
        Guid userId,
        bool includeArchived = false,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureDefaultsSeededAsync(userId, cancellationToken);

        var areas = await dbContext
            .LifeAreas.AsNoTracking()
            .Where(a => a.UserId == userId && (includeArchived || !a.IsArchived))
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);

        var goalCounts = await dbContext
            .Goals.AsNoTracking()
            .Where(g => g.UserId == userId && g.LifeAreaId != null && g.Status == GoalStatus.Active)
            .GroupBy(g => g.LifeAreaId!.Value)
            .Select(g => new { LifeAreaId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.LifeAreaId, x => x.Count, cancellationToken);

        var habitCounts = await dbContext
            .Habits.AsNoTracking()
            .Where(h => h.UserId == userId && h.LifeAreaId != null && !h.IsArchived)
            .GroupBy(h => h.LifeAreaId!.Value)
            .Select(h => new { LifeAreaId = h.Key, Count = h.Count() })
            .ToDictionaryAsync(x => x.LifeAreaId, x => x.Count, cancellationToken);

        return areas
            .Select(a => new LifeAreaDto(
                a.Id,
                a.Name,
                a.IconName,
                a.ColorToken,
                a.SortOrder,
                a.IsArchived,
                goalCounts.GetValueOrDefault(a.Id),
                habitCounts.GetValueOrDefault(a.Id),
                a.CreatedAt,
                a.ModifiedAt
            ))
            .ToList();
    }

    public async Task<LifeAreaDto> CreateAsync(
        Guid userId,
        UpsertLifeAreaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureDefaultsSeededAsync(userId, cancellationToken);

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException("Life Area name is required.", "Invalid life area");
        }

        var entity = new LifeArea
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            IconName = string.IsNullOrWhiteSpace(request.IconName)
                ? "category"
                : request.IconName.Trim(),
            ColorToken = string.IsNullOrWhiteSpace(request.ColorToken)
                ? "primary"
                : request.ColorToken.Trim(),
            SortOrder = request.SortOrder,
            IsArchived = request.IsArchived,
        };

        dbContext.LifeAreas.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new LifeAreaDto(
            entity.Id,
            entity.Name,
            entity.IconName,
            entity.ColorToken,
            entity.SortOrder,
            entity.IsArchived,
            0,
            0,
            entity.CreatedAt,
            entity.ModifiedAt
        );
    }

    public async Task<LifeAreaDto?> UpdateAsync(
        Guid userId,
        Guid id,
        UpsertLifeAreaRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext.LifeAreas.FirstOrDefaultAsync(
            a => a.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to modify this life area.");
        }

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException("Life Area name is required.", "Invalid life area");
        }

        entity.Name = name;
        entity.IconName = string.IsNullOrWhiteSpace(request.IconName)
            ? "category"
            : request.IconName.Trim();
        entity.ColorToken = string.IsNullOrWhiteSpace(request.ColorToken)
            ? "primary"
            : request.ColorToken.Trim();
        entity.SortOrder = request.SortOrder;
        entity.IsArchived = request.IsArchived;

        await dbContext.SaveChangesAsync(cancellationToken);

        var goalCount = await dbContext
            .Goals.AsNoTracking()
            .CountAsync(
                g => g.UserId == userId && g.LifeAreaId == id && g.Status == GoalStatus.Active,
                cancellationToken
            );
        var habitCount = await dbContext
            .Habits.AsNoTracking()
            .CountAsync(
                h => h.UserId == userId && h.LifeAreaId == id && !h.IsArchived,
                cancellationToken
            );

        return new LifeAreaDto(
            entity.Id,
            entity.Name,
            entity.IconName,
            entity.ColorToken,
            entity.SortOrder,
            entity.IsArchived,
            goalCount,
            habitCount,
            entity.CreatedAt,
            entity.ModifiedAt
        );
    }

    public async Task<bool> DeleteAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.LifeAreas.FirstOrDefaultAsync(
            a => a.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException("You do not have permission to delete this life area.");
        }

        var goals = await dbContext
            .Goals.Where(g => g.LifeAreaId == id)
            .ToListAsync(cancellationToken);
        foreach (var goal in goals)
        {
            goal.LifeAreaId = null;
        }

        var habits = await dbContext
            .Habits.Where(h => h.LifeAreaId == id)
            .ToListAsync(cancellationToken);
        foreach (var habit in habits)
        {
            habit.LifeAreaId = null;
        }

        dbContext.LifeAreas.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }
}
