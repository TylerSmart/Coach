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
    ICoachRealtimeNotifier realtimeNotifier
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

        var routineStacks = await dbContext
            .RoutineStacks.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsArchived)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Name)
            .ToListAsync(cancellationToken);

        var checkInEntity = await dbContext
            .DailyCheckIns.AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.UserId == userId && c.LocalDate == targetDate,
                cancellationToken
            );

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

        var scheduledHabits = actionableHabits
            .Where(h => h.Adherence.IsScheduledToday || h.Adherence.TodayLog is not null)
            .ToList();
        var unscheduledActiveHabits = actionableHabits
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
        var neverMissTwice = actionableHabits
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
        var remaining = scheduledHabits.Count(h => h.Adherence.TodayLog is null);
        var avgConsistency =
            actionableHabits.Count == 0
                ? 0.0
                : Math.Round(actionableHabits.Average(h => h.Adherence.Rolling30DayConsistency), 1);

        var checkInDto = checkInEntity is null
            ? new DailyCheckInDto(
                null,
                targetDate,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null
            )
            : MapCheckInDto(checkInEntity);

        return new TodayPlanDto(
            targetDate,
            prefs.TimeZoneId,
            checkInDto,
            new TodaySummaryCountsDto(
                scheduledHabits.Count,
                completedFull,
                completedMin,
                plannedSkips,
                slipped,
                remaining,
                neverMissTwice.Count,
                avgConsistency
            ),
            neverMissTwice,
            routines,
            standaloneHabits,
            unscheduledActiveHabits,
            dueMilestones,
            followingHabits
        );
    }

    public async Task<DailyCheckInDto> UpsertDailyCheckInAsync(
        Guid userId,
        UpsertDailyCheckInRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var localDate =
            request.LocalDate
            ?? await preferencesService.GetUserLocalDateAsync(
                userId,
                cancellationToken: cancellationToken
            );

        var mutationId = string.IsNullOrWhiteSpace(request.ClientMutationId)
            ? null
            : request.ClientMutationId.Trim();

        if (mutationId is not null)
        {
            var existingByMutation = await dbContext
                .DailyCheckIns.AsNoTracking()
                .FirstOrDefaultAsync(
                    c => c.UserId == userId && c.ClientMutationId == mutationId,
                    cancellationToken
                );
            if (existingByMutation is not null)
            {
                return MapCheckInDto(existingByMutation);
            }
        }

        var entity = await dbContext.DailyCheckIns.FirstOrDefaultAsync(
            c => c.UserId == userId && c.LocalDate == localDate,
            cancellationToken
        );

        var isNew = entity is null;
        entity ??= new DailyCheckIn
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            LocalDate = localDate,
        };

        if (request.MorningIntention is not null)
        {
            entity.MorningIntention = string.IsNullOrWhiteSpace(request.MorningIntention)
                ? null
                : request.MorningIntention.Trim();
        }

        if (request.MorningEnergyPulse.HasValue)
        {
            entity.MorningEnergyPulse = request.MorningEnergyPulse.Value;
        }

        if (request.MorningMoodPulse.HasValue)
        {
            entity.MorningMoodPulse = request.MorningMoodPulse.Value;
        }

        if (request.EveningReflection is not null)
        {
            entity.EveningReflection = string.IsNullOrWhiteSpace(request.EveningReflection)
                ? null
                : request.EveningReflection.Trim();
        }

        if (request.EveningEnergyPulse.HasValue)
        {
            entity.EveningEnergyPulse = request.EveningEnergyPulse.Value;
        }

        if (request.EveningMoodPulse.HasValue)
        {
            entity.EveningMoodPulse = request.EveningMoodPulse.Value;
        }

        entity.ClientMutationId = mutationId;

        if (isNew)
        {
            dbContext.DailyCheckIns.Add(entity);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyUserAsync(
            userId,
            CoachRealtimeEvents.CheckInUpdated,
            new { localDate },
            cancellationToken
        );

        return MapCheckInDto(entity);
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
                else if (
                    string.Equals(
                        mutation.MutationType,
                        "DailyCheckIn",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    if (mutation.DailyCheckIn is null)
                    {
                        results.Add(
                            new OfflineSyncResultItemDto(
                                mutationId,
                                false,
                                false,
                                "DailyCheckIn payload is required."
                            )
                        );
                        continue;
                    }

                    var alreadyExists = await dbContext
                        .DailyCheckIns.AsNoTracking()
                        .AnyAsync(
                            c => c.UserId == userId && c.ClientMutationId == mutationId,
                            cancellationToken
                        );

                    await UpsertDailyCheckInAsync(
                        userId,
                        mutation.DailyCheckIn with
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

    private static DailyCheckInDto MapCheckInDto(DailyCheckIn c) =>
        new(
            c.Id,
            c.LocalDate,
            c.MorningIntention,
            c.MorningEnergyPulse,
            c.MorningMoodPulse,
            c.EveningReflection,
            c.EveningEnergyPulse,
            c.EveningMoodPulse,
            c.AiMorningBriefing,
            c.AiEveningBriefing,
            c.ModifiedAt
        );
}
