using App.Core.Coach;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class TodayService(
    AppDbContext dbContext,
    ICoachPreferencesService preferencesService,
    ILifeAreaService lifeAreaService,
    IHabitService habitService,
    IGoalService goalService
) : ITodayService
{
    public async Task<TodayPlanDto> GetTodayPlanAsync(
        Guid userId,
        DateOnly? localDate = null,
        CancellationToken cancellationToken = default
    )
    {
        await lifeAreaService.EnsureDefaultsSeededAsync(userId, cancellationToken);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var targetDate = localDate ?? CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);

        var habits = await habitService.GetHabitsAsync(
            userId,
            includeArchived: false,
            referenceDate: targetDate,
            cancellationToken: cancellationToken
        );

        var activeGoals = await goalService.GetGoalsAsync(
            userId,
            status: GoalStatus.Active,
            includeArchived: false,
            cancellationToken: cancellationToken
        );

        var routineStacks = await dbContext
            .RoutineStacks.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsArchived)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Name)
            .ToListAsync(cancellationToken);

        var dueMilestones = await dbContext
            .GoalMilestones.AsNoTracking()
            .Include(m => m.Goal)
            .Where(m =>
                (
                    m.Goal.UserId == userId
                    || m.Goal.Shares.Any(s =>
                        s.UserId == userId
                        && s.Status == ShareStatus.Accepted
                        && s.Role == ShareRole.Collaborator
                    )
                )
                && m.Goal.Status == GoalStatus.Active
                && !m.IsCompleted
                && m.DueDate != null
                && m.DueDate <= targetDate.AddDays(3)
            )
            .OrderBy(m => m.DueDate)
            .ThenBy(m => m.SortOrder)
            .Select(m => new TodayMilestoneItemDto(
                m.Id,
                m.GoalId,
                m.Goal.Title,
                m.Title,
                m.DueDate,
                m.EstimatedMinutes,
                m.IsCompleted,
                m.DueDate < targetDate
            ))
            .ToListAsync(cancellationToken);

        var actionableHabits = habits.Where(h => h.AccessRole != ShareAccessRole.Viewer).ToList();
        var followingHabits = habits.Where(h => h.AccessRole == ShareAccessRole.Viewer).ToList();

        var anytimeHabits = actionableHabits
            .Where(h =>
                h.CadenceType == HabitCadenceType.Unscheduled
                && (h.StartDate <= targetDate || h.Adherence.TodayLog is not null)
            )
            .ToList();

        var scheduledPool = actionableHabits
            .Where(h => h.CadenceType != HabitCadenceType.Unscheduled)
            .ToList();

        var scheduledHabits = scheduledPool
            .Where(h => h.Adherence.IsScheduledToday || h.Adherence.TodayLog is not null)
            .ToList();
        var unscheduledActiveHabits = scheduledPool
            .Where(h => !h.Adherence.IsScheduledToday && h.Adherence.TodayLog is null)
            .ToList();

        var habitsByRoutine = scheduledHabits
            .Where(h => h.RoutineStackId.HasValue)
            .GroupBy(h => h.RoutineStackId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.RoutineOrder ?? int.MaxValue).ToList());

        var routines = routineStacks
            .Where(r => habitsByRoutine.ContainsKey(r.Id))
            .Select(r =>
            {
                var members = habitsByRoutine[r.Id];
                var completed = members.Count(h =>
                    h.Adherence.TodayLog?.Status
                        is HabitLogStatus.Full
                            or HabitLogStatus.MinimumViable
                            or HabitLogStatus.PlannedSkip
                );
                return new TodayRoutineGroupDto(
                    r.Id,
                    r.Name,
                    r.Description,
                    r.PreferredWindowStartLocal,
                    r.PreferredWindowEndLocal,
                    r.ScheduleAsSingleBlock,
                    members.Sum(m => m.EstimatedMinutes ?? 15),
                    completed,
                    members.Count,
                    members
                );
            })
            .ToList();

        var standaloneHabits = scheduledHabits.Where(h => !h.RoutineStackId.HasValue).ToList();
        var neverMissTwice = scheduledPool
            .Where(h => h.Adherence.IsNeverMissTwiceActive)
            .OrderByDescending(h => h.Adherence.HabitStrength)
            .ToList();

        var completedFull = scheduledHabits.Count(h =>
            h.Adherence.TodayLog?.Status == HabitLogStatus.Full
        );
        var completedMin = scheduledHabits.Count(h =>
            h.Adherence.TodayLog?.Status == HabitLogStatus.MinimumViable
        );
        var plannedSkips = scheduledHabits.Count(h =>
            h.Adherence.TodayLog?.Status == HabitLogStatus.PlannedSkip
        );
        var slipped = scheduledHabits.Count(h =>
            h.Adherence.TodayLog?.Status is HabitLogStatus.Slipped or HabitLogStatus.Missed
        );
        var remaining = scheduledHabits.Count(h =>
            h.Adherence.TodayLog is null || h.Adherence.TodayLog.Status == HabitLogStatus.InProgress
        );
        var avgConsistency =
            scheduledPool.Count == 0
                ? 0.0
                : Math.Round(scheduledPool.Average(h => h.Adherence.Rolling30DayConsistency), 1);

        var completedAnytime = anytimeHabits.Count(h =>
            h.Adherence.TodayLog?.Status is HabitLogStatus.Full or HabitLogStatus.MinimumViable
        );

        return new TodayPlanDto(
            targetDate,
            prefs.TimeZoneId,
            new TodaySummaryCountsDto(
                scheduledHabits.Count,
                completedFull,
                completedMin,
                plannedSkips,
                slipped,
                remaining,
                neverMissTwice.Count,
                avgConsistency,
                anytimeHabits.Count,
                completedAnytime
            ),
            neverMissTwice,
            routines,
            standaloneHabits,
            anytimeHabits,
            unscheduledActiveHabits,
            dueMilestones,
            activeGoals,
            followingHabits
        );
    }

    public async Task<SosRescueContextDto> GetSosRescueContextAsync(
        Guid userId,
        Guid? habitId = null,
        CancellationToken cancellationToken = default
    )
    {
        if (habitId.HasValue)
        {
            var habit =
                await habitService.GetHabitByIdAsync(
                    userId,
                    habitId.Value,
                    cancellationToken: cancellationToken
                ) ?? throw new NotFoundException($"Habit '{habitId.Value}' was not found.");

            return BuildSosContext(habit);
        }

        var allHabits = await habitService.GetHabitsAsync(
            userId,
            includeArchived: false,
            cancellationToken: cancellationToken
        );

        var candidate =
            allHabits.FirstOrDefault(h => h.Adherence.IsNeverMissTwiceActive)
            ?? allHabits.FirstOrDefault(h =>
                h.Kind == HabitKind.QuitAvoid && h.Adherence.TodayLog is null
            )
            ?? allHabits.FirstOrDefault(h =>
                h.Adherence.IsScheduledToday && h.Adherence.TodayLog is null
            )
            ?? allHabits.FirstOrDefault();

        if (candidate is null)
        {
            return new SosRescueContextDto(
                null,
                "Take a 2-Minute Reset",
                null,
                null,
                "Protect your momentum by shrinking the commitment, not abandoning it.",
                "If today feels overwhelming, pause for 2 minutes, breathe, and pick one tiny win.",
                "2-minute reset",
                null,
                null,
                180,
                0,
                0,
                false,
                "Pause for 180 seconds before acting on an urge or skipping. Urges crest and subside faster than you think."
            );
        }

        return BuildSosContext(candidate);
    }

    public async Task<OfflineSyncBatchResponse> ProcessOfflineSyncBatchAsync(
        Guid userId,
        OfflineSyncBatchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var results = new List<OfflineSyncResultItemDto>(request.Mutations.Count);

        foreach (var mutation in request.Mutations)
        {
            var mutationId = mutation.ClientMutationId.Trim();
            if (string.IsNullOrWhiteSpace(mutationId))
            {
                results.Add(
                    new OfflineSyncResultItemDto(
                        mutation.ClientMutationId,
                        false,
                        false,
                        "ClientMutationId is required."
                    )
                );
                continue;
            }

            try
            {
                if (
                    string.Equals(
                        mutation.MutationType,
                        "HabitLog",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    if (!mutation.HabitId.HasValue || mutation.HabitLog is null)
                    {
                        results.Add(
                            new OfflineSyncResultItemDto(
                                mutationId,
                                false,
                                false,
                                "HabitId and HabitLog payload are required."
                            )
                        );
                        continue;
                    }

                    var alreadyExists = await dbContext
                        .HabitLogs.AsNoTracking()
                        .AnyAsync(
                            l => l.UserId == userId && l.ClientMutationId == mutationId,
                            cancellationToken
                        );

                    await habitService.RecordLogAsync(
                        userId,
                        mutation.HabitId.Value,
                        mutation.HabitLog with
                        {
                            ClientMutationId = mutationId,
                        },
                        cancellationToken
                    );

                    results.Add(
                        new OfflineSyncResultItemDto(mutationId, true, alreadyExists, null)
                    );
                }
                else
                {
                    results.Add(
                        new OfflineSyncResultItemDto(
                            mutationId,
                            false,
                            false,
                            $"Unsupported mutation type '{mutation.MutationType}'."
                        )
                    );
                }
            }
            catch (Exception ex)
                when (ex is DomainValidationException or ForbiddenException or NotFoundException)
            {
                results.Add(new OfflineSyncResultItemDto(mutationId, false, false, ex.Message));
            }
        }

        return new OfflineSyncBatchResponse(results);
    }

    private static SosRescueContextDto BuildSosContext(HabitDto habit)
    {
        var guidance =
            habit.Kind == HabitKind.QuitAvoid
                ? "Ride out the next 3 minutes without acting on the urge. Remember your personal 'why' and switch environments if needed."
            : habit.MinimumViableTitle is { Length: > 0 } mv
                ? $"Don't break the chain on hard days — shrink the bar to '{mv}' so the identity vote still counts."
            : "Scale today's rep down to a 2-minute Minimum Viable version instead of skipping completely.";

        return new SosRescueContextDto(
            habit.Id,
            habit.Title,
            habit.Kind,
            habit.GoalTitle,
            habit.WhyStatement,
            habit.IfThenPlan,
            habit.MinimumViableTitle,
            habit.MinimumViableTarget,
            habit.TargetUnit,
            RecommendedPauseSeconds: 180,
            habit.Adherence.CurrentStreak,
            habit.Adherence.Rolling30DayConsistency,
            habit.Adherence.IsNeverMissTwiceActive,
            guidance
        );
    }
}
