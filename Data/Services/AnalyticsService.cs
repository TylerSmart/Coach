using System.Globalization;
using System.Text.Json;
using App.Core.Ai;
using App.Core.Analytics;
using App.Core.Coach;
using App.Core.Notifications;
using App.Core.Scheduling;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class AnalyticsService(
    AppDbContext dbContext,
    ICoachPreferencesService preferencesService,
    IHabitService habitService,
    IGoalService goalService,
    INotificationService notificationService,
    ICoachRealtimeNotifier realtimeNotifier
) : IAnalyticsService
{
    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly IReadOnlyDictionary<DateOnly, HabitLogPoint> EmptyLogPoints =
        new Dictionary<DateOnly, HabitLogPoint>();

    public async Task<HabitAnalyticsOverviewDto> GetOverviewAsync(
        Guid userId,
        int days = 90,
        Guid? habitId = null,
        Guid? goalId = null,
        int? heatmapYear = null,
        CancellationToken cancellationToken = default
    )
    {
        var clampedDays = Math.Clamp(days, 7, 365);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var today = CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);
        var startDate = today.AddDays(-(clampedDays - 1));

        var (heatmapStartDate, heatmapEndDate, effectiveHeatmapYear) = ResolveHeatmapRange(
            today,
            clampedDays,
            heatmapYear
        );

        var habitEntities = await LoadScopedHabitsAsync(userId, habitId, goalId, cancellationToken);
        var habitIds = habitEntities.Select(h => h.Id).ToList();

        var sharedCompletionIds = habitEntities
            .Where(h => h.SharingMode == HabitSharingMode.SharedCompletion)
            .Select(h => h.Id)
            .ToHashSet();
        var viewerIds = habitEntities
            .Where(h =>
                h.UserId != userId
                && !h.Shares.Any(s =>
                    s.UserId == userId
                    && s.Status == ShareStatus.Accepted
                    && s.Role == ShareRole.Collaborator
                )
            )
            .Select(h => h.Id)
            .ToHashSet();

        var minLogDate =
            habitIds.Count == 0
                ? null
                : await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        habitIds.Contains(l.HabitId)
                        && (
                            l.UserId == userId
                            || sharedCompletionIds.Contains(l.HabitId)
                            || viewerIds.Contains(l.HabitId)
                        )
                    )
                    .Select(l => (DateOnly?)l.LocalDate)
                    .MinAsync(cancellationToken);

        var milestoneScope = await LoadMilestoneScopeAsync(
            userId,
            habitId,
            goalId,
            prefs.TimeZoneId,
            cancellationToken
        );

        var availableHeatmapYears = ComputeAvailableHeatmapYears(
            today,
            minLogDate?.Year,
            habitEntities.Count == 0 ? null : habitEntities.Min(h => h.StartDate).Year,
            milestoneScope.MinCompletedYear
        );

        var lookbackStart = today.AddDays(-180);
        if (startDate.AddDays(-90) < lookbackStart)
        {
            lookbackStart = startDate.AddDays(-90);
        }
        if (heatmapStartDate < lookbackStart)
        {
            lookbackStart = heatmapStartDate;
        }
        var lookbackEnd = heatmapEndDate > today ? heatmapEndDate : today;

        var rawAllLogs =
            habitIds.Count == 0
                ? []
                : await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        habitIds.Contains(l.HabitId)
                        && (
                            l.UserId == userId
                            || sharedCompletionIds.Contains(l.HabitId)
                            || viewerIds.Contains(l.HabitId)
                        )
                        && l.LocalDate >= lookbackStart
                        && l.LocalDate <= lookbackEnd
                    )
                    .ToListAsync(cancellationToken);

        var rawLogsByHabit = rawAllLogs
            .GroupBy(l => l.HabitId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var allLogs = habitEntities
            .SelectMany(h =>
            {
                var role =
                    h.UserId == userId ? ShareAccessRole.Owner
                    : h.Shares.Any(s =>
                        s.UserId == userId
                        && s.Status == ShareStatus.Accepted
                        && s.Role == ShareRole.Collaborator
                    )
                        ? ShareAccessRole.Collaborator
                    : ShareAccessRole.Viewer;
                return CoachServiceHelpers.SelectLogsForHabit(
                    h,
                    userId,
                    role,
                    rawLogsByHabit.GetValueOrDefault(h.Id) ?? []
                );
            })
            .ToList();

        var passes = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(p => p.Habits)
            .Where(p =>
                p.UserId == userId && p.EndDate >= lookbackStart && p.StartDate <= lookbackEnd
            )
            .ToListAsync(cancellationToken);

        var checkIns = await dbContext
            .DailyCheckIns.AsNoTracking()
            .Where(c => c.UserId == userId && c.LocalDate >= startDate && c.LocalDate <= today)
            .ToDictionaryAsync(c => c.LocalDate, cancellationToken);

        var logsByHabit = allLogs
            .GroupBy(l => l.HabitId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.LocalDate));

        var specsByHabit = habitEntities.ToDictionary(
            h => h.Id,
            CoachServiceHelpers.ToScheduleSpec
        );

        var pointLogsByHabit = allLogs
            .GroupBy(l => l.HabitId)
            .ToDictionary(
                g => g.Key,
                g =>
                    (IReadOnlyList<HabitLogPoint>)
                        g.Select(l => new HabitLogPoint(l.LocalDate, l.Status, l.LoggedValue))
                            .ToList()
            );

        var vacationsByHabit = BuildVacationsByHabit(habitEntities, passes);

        var logPointsDictByHabit = pointLogsByHabit.ToDictionary(
            kv => kv.Key,
            kv =>
                (IReadOnlyDictionary<DateOnly, HabitLogPoint>)
                    kv.Value.ToDictionary(x => x.LocalDate)
        );

        // Current snapshot KPIs across selected habits
        var currentSnapshots = habitEntities
            .Select(h =>
                AdherenceCalculator.EvaluateHabit(
                    specsByHabit[h.Id],
                    pointLogsByHabit.GetValueOrDefault(h.Id, []),
                    vacationsByHabit[h.Id],
                    today
                )
            )
            .ToList();

        var overall30 =
            currentSnapshots.Count == 0
                ? 0.0
                : Math.Round(currentSnapshots.Average(s => s.Rolling30DayConsistency), 1);
        var overall90 =
            currentSnapshots.Count == 0
                ? 0.0
                : Math.Round(currentSnapshots.Average(s => s.Rolling90DayConsistency), 1);
        var avgStrength =
            currentSnapshots.Count == 0
                ? 0.0
                : Math.Round(currentSnapshots.Average(s => s.HabitStrength), 1);

        var windowLogs = allLogs
            .Where(l => l.LocalDate >= startDate && l.LocalDate <= today)
            .ToList();
        var totalFull = windowLogs.Count(l => l.Status == HabitLogStatus.Full);
        var totalMin = windowLogs.Count(l => l.Status == HabitLogStatus.MinimumViable);
        var totalSlips = windowLogs.Count(l =>
            l.Status is HabitLogStatus.Slipped or HabitLogStatus.Missed
        );

        // TimeOfDay + Weekday + Energy Pulse accumulation across selected window
        var windowBuckets = new Dictionary<string, (int Due, int Completed)>
        {
            ["Morning"] = (0, 0),
            ["Midday"] = (0, 0),
            ["Afternoon"] = (0, 0),
            ["Evening"] = (0, 0),
            ["Anytime"] = (0, 0),
        };
        var weekdayOrder = new[]
        {
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday,
            DayOfWeek.Saturday,
            DayOfWeek.Sunday,
        };
        var weekdayBuckets = weekdayOrder.ToDictionary(d => d, _ => (Due: 0, Completed: 0));
        var energyRatesByLevel = Enumerable
            .Range(1, 5)
            .ToDictionary(lvl => lvl, _ => new List<double>());

        for (var d = startDate; d <= today; d = d.AddDays(1))
        {
            var dayFull = 0;
            var dayMin = 0;
            var dayDue = 0;

            foreach (var h in habitEntities)
            {
                var spec = specsByHabit[h.Id];
                var scheduled = AdherenceCalculator.IsScheduledOnDate(spec, d);
                var logDict =
                    logPointsDictByHabit.GetValueOrDefault(h.Id)
                    ?? new Dictionary<DateOnly, HabitLogPoint>();
                var eff = AdherenceCalculator.GetEffectiveStatusForDate(
                    spec,
                    logDict,
                    vacationsByHabit[h.Id],
                    d,
                    today
                );

                if (scheduled || eff is not null)
                {
                    if (eff == HabitLogStatus.PlannedSkip)
                    {
                        continue;
                    }

                    var countAsDue = scheduled && !(d == today && eff is null);
                    if (countAsDue || eff is not null)
                    {
                        dayDue++;
                        var completed = eff is HabitLogStatus.Full or HabitLogStatus.MinimumViable;
                        var window = ClassifyTimeWindow(h.PreferredWindowStartLocal);
                        var wb = windowBuckets[window];
                        windowBuckets[window] = (wb.Due + 1, wb.Completed + (completed ? 1 : 0));

                        var wdb = weekdayBuckets[d.DayOfWeek];
                        weekdayBuckets[d.DayOfWeek] = (
                            wdb.Due + 1,
                            wdb.Completed + (completed ? 1 : 0)
                        );
                    }

                    if (eff == HabitLogStatus.Full)
                    {
                        dayFull++;
                    }
                    else if (eff == HabitLogStatus.MinimumViable)
                    {
                        dayMin++;
                    }
                }
            }

            if (dayDue > 0 && checkIns.TryGetValue(d, out var chk))
            {
                var pulse = chk.MorningEnergyPulse ?? chk.EveningEnergyPulse;
                if (pulse is >= 1 and <= 5)
                {
                    var dayRate = Math.Round(((dayFull + dayMin) / (double)dayDue) * 100.0, 1);
                    energyRatesByLevel[pulse.Value].Add(dayRate);
                }
            }
        }

        // Calendar heatmap matching selected timeframe (or selected calendar year)
        var heatmap = BuildHeatmapCells(
            heatmapStartDate,
            heatmapEndDate,
            today,
            habitEntities,
            specsByHabit,
            logPointsDictByHabit,
            vacationsByHabit,
            milestoneScope.CompletionsByDate
        );

        // Trend points sampled across the selected window
        var stepDays = Math.Max(1, clampedDays / 24);
        var sampleDates = new List<DateOnly>();
        for (var d = startDate; d < today; d = d.AddDays(stepDays))
        {
            sampleDates.Add(d);
        }
        sampleDates.Add(today);

        var trend = new List<StrengthTrendPointDto>(sampleDates.Count);
        foreach (var pt in sampleDates)
        {
            if (habitEntities.Count == 0)
            {
                trend.Add(new StrengthTrendPointDto(pt, 0, 0));
                continue;
            }

            var snaps = habitEntities
                .Select(h =>
                    AdherenceCalculator.EvaluateHabit(
                        specsByHabit[h.Id],
                        pointLogsByHabit.GetValueOrDefault(h.Id, []),
                        vacationsByHabit[h.Id],
                        pt
                    )
                )
                .ToList();

            trend.Add(
                new StrengthTrendPointDto(
                    pt,
                    Math.Round(snaps.Average(s => s.Rolling30DayConsistency), 1),
                    Math.Round(snaps.Average(s => s.HabitStrength), 1)
                )
            );
        }

        // Friction reason breakdown
        var tagCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var totalTagMentions = 0;
        foreach (
            var slip in windowLogs.Where(l =>
                l.Status is HabitLogStatus.Slipped or HabitLogStatus.Missed
            )
        )
        {
            foreach (var tag in CoachServiceHelpers.DeserializeTags(slip.SlipReasonTagsJson))
            {
                tagCounts[tag] = tagCounts.GetValueOrDefault(tag) + 1;
                totalTagMentions++;
            }
        }

        var frictionTags = tagCounts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key)
            .Select(kv => new FrictionBreakdownItemDto(
                kv.Key,
                kv.Value,
                totalTagMentions == 0
                    ? 0
                    : Math.Round((kv.Value / (double)totalTagMentions) * 100.0, 1)
            ))
            .ToList();

        var byTimeOfDay = new[] { "Morning", "Midday", "Afternoon", "Evening", "Anytime" }
            .Select(w =>
            {
                var b = windowBuckets[w];
                return new TimeOfDayBreakdownItemDto(
                    w,
                    b.Due,
                    b.Completed,
                    b.Due == 0 ? 0 : Math.Round((b.Completed / (double)b.Due) * 100.0, 1)
                );
            })
            .ToList();

        var byWeekday = weekdayOrder
            .Select(dow =>
            {
                var b = weekdayBuckets[dow];
                return new WeekdayBreakdownItemDto(
                    dow.ToString()[..3],
                    b.Due,
                    b.Completed,
                    b.Due == 0 ? 0 : Math.Round((b.Completed / (double)b.Due) * 100.0, 1)
                );
            })
            .ToList();

        var byEnergyPulse = Enumerable
            .Range(1, 5)
            .Select(lvl =>
            {
                var list = energyRatesByLevel[lvl];
                return new EnergyCorrelationPointDto(
                    lvl,
                    list.Count,
                    list.Count == 0 ? 0 : Math.Round(list.Average(), 1)
                );
            })
            .ToList();

        var goals = await goalService.GetGoalsAsync(
            userId,
            includeArchived: false,
            cancellationToken: cancellationToken
        );
        var scopedGoals = goalId.HasValue
            ? goals.Where(g => g.Id == goalId.Value).ToList()
            : goals.ToList();
        var goalTimelines = scopedGoals
            .Select(g => new GoalTimelineSummaryDto(
                g.Id,
                g.Title,
                g.Status,
                g.TargetDate,
                g.TotalMilestoneCount,
                g.CompletedMilestoneCount,
                g.ProgressPercent
            ))
            .ToList();

        return new HabitAnalyticsOverviewDto(
            StartDate: startDate,
            EndDate: today,
            ActiveHabitsCount: habitEntities.Count,
            OverallRolling30DayRate: overall30,
            OverallRolling90DayRate: overall90,
            AverageHabitStrength: avgStrength,
            TotalCompletions: totalFull,
            TotalMinimumViable: totalMin,
            TotalSlips: totalSlips,
            Heatmap: heatmap,
            Trend: trend,
            FrictionTags: frictionTags,
            ByTimeOfDay: byTimeOfDay,
            ByWeekday: byWeekday,
            ByEnergyPulse: byEnergyPulse,
            GoalTimelines: goalTimelines,
            HeatmapStartDate: heatmapStartDate,
            HeatmapEndDate: heatmapEndDate,
            HeatmapYear: effectiveHeatmapYear,
            AvailableHeatmapYears: availableHeatmapYears
        );
    }

    public async Task<ConsistencyHeatmapDto> GetHeatmapAsync(
        Guid userId,
        int days = 365,
        Guid? habitId = null,
        Guid? goalId = null,
        int? year = null,
        CancellationToken cancellationToken = default
    )
    {
        var clampedDays = Math.Clamp(days, 7, 366);
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var today = CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);
        var (heatmapStartDate, heatmapEndDate, effectiveYear) = ResolveHeatmapRange(
            today,
            clampedDays,
            year
        );

        var habitEntities = await LoadScopedHabitsAsync(userId, habitId, goalId, cancellationToken);
        var habitIds = habitEntities.Select(h => h.Id).ToList();

        var sharedCompletionIds = habitEntities
            .Where(h => h.SharingMode == HabitSharingMode.SharedCompletion)
            .Select(h => h.Id)
            .ToHashSet();
        var viewerIds = habitEntities
            .Where(h =>
                h.UserId != userId
                && !h.Shares.Any(s =>
                    s.UserId == userId
                    && s.Status == ShareStatus.Accepted
                    && s.Role == ShareRole.Collaborator
                )
            )
            .Select(h => h.Id)
            .ToHashSet();

        var minLogDate =
            habitIds.Count == 0
                ? null
                : await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        habitIds.Contains(l.HabitId)
                        && (
                            l.UserId == userId
                            || sharedCompletionIds.Contains(l.HabitId)
                            || viewerIds.Contains(l.HabitId)
                        )
                    )
                    .Select(l => (DateOnly?)l.LocalDate)
                    .MinAsync(cancellationToken);

        var milestoneScope = await LoadMilestoneScopeAsync(
            userId,
            habitId,
            goalId,
            prefs.TimeZoneId,
            cancellationToken
        );

        var availableYears = ComputeAvailableHeatmapYears(
            today,
            minLogDate?.Year,
            habitEntities.Count == 0 ? null : habitEntities.Min(h => h.StartDate).Year,
            milestoneScope.MinCompletedYear
        );

        var rangeEnd = heatmapEndDate > today ? today : heatmapEndDate;
        var rawAllLogs =
            habitIds.Count == 0 || heatmapStartDate > rangeEnd
                ? []
                : await dbContext
                    .HabitLogs.AsNoTracking()
                    .Where(l =>
                        habitIds.Contains(l.HabitId)
                        && (
                            l.UserId == userId
                            || sharedCompletionIds.Contains(l.HabitId)
                            || viewerIds.Contains(l.HabitId)
                        )
                        && l.LocalDate >= heatmapStartDate
                        && l.LocalDate <= rangeEnd
                    )
                    .ToListAsync(cancellationToken);

        var rawLogsByHabit = rawAllLogs
            .GroupBy(l => l.HabitId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var allLogs = habitEntities
            .SelectMany(h =>
            {
                var role =
                    h.UserId == userId ? ShareAccessRole.Owner
                    : h.Shares.Any(s =>
                        s.UserId == userId
                        && s.Status == ShareStatus.Accepted
                        && s.Role == ShareRole.Collaborator
                    )
                        ? ShareAccessRole.Collaborator
                    : ShareAccessRole.Viewer;
                return CoachServiceHelpers.SelectLogsForHabit(
                    h,
                    userId,
                    role,
                    rawLogsByHabit.GetValueOrDefault(h.Id) ?? []
                );
            })
            .ToList();

        var passes =
            heatmapStartDate > rangeEnd
                ? []
                : await dbContext
                    .VacationPasses.AsNoTracking()
                    .Include(p => p.Habits)
                    .Where(p =>
                        p.UserId == userId
                        && p.EndDate >= heatmapStartDate
                        && p.StartDate <= rangeEnd
                    )
                    .ToListAsync(cancellationToken);

        var specsByHabit = habitEntities.ToDictionary(
            h => h.Id,
            CoachServiceHelpers.ToScheduleSpec
        );

        var logPointsDictByHabit = allLogs
            .GroupBy(l => l.HabitId)
            .ToDictionary(
                g => g.Key,
                g =>
                    (IReadOnlyDictionary<DateOnly, HabitLogPoint>)
                        g.Select(l => new HabitLogPoint(l.LocalDate, l.Status, l.LoggedValue))
                            .ToDictionary(x => x.LocalDate)
            );

        var vacationsByHabit = BuildVacationsByHabit(habitEntities, passes);

        var cells = BuildHeatmapCells(
            heatmapStartDate,
            heatmapEndDate,
            today,
            habitEntities,
            specsByHabit,
            logPointsDictByHabit,
            vacationsByHabit,
            milestoneScope.CompletionsByDate
        );

        return new ConsistencyHeatmapDto(
            StartDate: heatmapStartDate,
            EndDate: heatmapEndDate,
            Year: effectiveYear,
            AvailableYears: availableYears,
            IncludedHabitsCount: habitEntities.Count,
            IncludedGoalsCount: milestoneScope.IncludedGoalsCount,
            Cells: cells
        );
    }

    public async Task<RampUpEvaluationResultDto> EvaluateProgressiveRampUpsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var today = CoachServiceHelpers.ResolveUserLocalDate(prefs.TimeZoneId);

        var rampHabits = await dbContext
            .Habits.Where(h =>
                h.UserId == userId
                && !h.IsArchived
                && h.RampEnabled
                && h.RampStepDelta != null
                && h.RampIntervalWeeks != null
                && h.TargetValue != null
            )
            .ToListAsync(cancellationToken);

        if (rampHabits.Count == 0)
        {
            return new RampUpEvaluationResultDto(0, []);
        }

        var habitIds = rampHabits.Select(h => h.Id).ToList();
        var lookbackStart = today.AddDays(-180);
        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Where(l =>
                l.UserId == userId && habitIds.Contains(l.HabitId) && l.LocalDate >= lookbackStart
            )
            .ToListAsync(cancellationToken);

        var passes = await dbContext
            .VacationPasses.AsNoTracking()
            .Include(p => p.Habits)
            .Where(p => p.UserId == userId && p.EndDate >= lookbackStart)
            .ToListAsync(cancellationToken);

        var pendingRampProposals = await dbContext
            .CoachProposals.AsNoTracking()
            .Where(p =>
                p.UserId == userId
                && p.Status == CoachProposalStatus.Pending
                && (
                    p.Type == CoachProposalType.RampTargetUp
                    || p.Type == CoachProposalType.RampTargetDown
                )
            )
            .ToListAsync(cancellationToken);

        var createdEntities = new List<CoachProposal>();

        foreach (var habit in rampHabits)
        {
            var alreadyPending = pendingRampProposals.Any(p =>
                p.PayloadJson.Contains(habit.Id.ToString(), StringComparison.OrdinalIgnoreCase)
            );
            if (alreadyPending)
            {
                continue;
            }

            var habitLogs = logs.Where(l => l.HabitId == habit.Id)
                .Select(l => new HabitLogPoint(l.LocalDate, l.Status, l.LoggedValue))
                .ToList();
            var habitVacations = passes
                .Where(p => p.AppliesToAllHabits || p.Habits.Any(vh => vh.HabitId == habit.Id))
                .Select(p => new VacationWindow(p.StartDate, p.EndDate))
                .ToList();

            var eval = AdherenceCalculator.EvaluateRampSuggestion(
                CoachServiceHelpers.ToScheduleSpec(habit),
                habitLogs,
                habitVacations,
                today,
                habit.RampStepDelta!.Value,
                habit.RampIntervalWeeks!.Value,
                habit.RampMaxTarget,
                habit.LastRampEvaluatedDate
            );

            if (!eval.ShouldPropose)
            {
                continue;
            }

            habit.LastRampEvaluatedDate = today;

            var propType = eval.IsStepUp
                ? CoachProposalType.RampTargetUp
                : CoachProposalType.RampTargetDown;
            var actionVerb = eval.IsStepUp ? "Step up" : "Ease down";
            var unitLabel = string.IsNullOrWhiteSpace(habit.TargetUnit)
                ? string.Empty
                : $" {habit.TargetUnit}";

            var proposal = new CoachProposal
            {
                UserId = userId,
                Type = propType,
                Status = CoachProposalStatus.Pending,
                Title =
                    $"{actionVerb} '{habit.Title}' from {eval.CurrentTarget:0.##} to {eval.ProposedTarget:0.##}{unitLabel}",
                Rationale = eval.Rationale,
                PayloadJson = CoachPromptBuilder.SerializeProposalPayload(
                    new CoachProposalPayload(HabitId: habit.Id, NewTargetValue: eval.ProposedTarget)
                ),
            };
            dbContext.CoachProposals.Add(proposal);
            createdEntities.Add(proposal);
        }

        if (createdEntities.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            foreach (var p in createdEntities)
            {
                await realtimeNotifier.NotifyUserAsync(
                    userId,
                    CoachRealtimeEvents.ProposalUpdated,
                    new CoachProposalDto(
                        p.Id,
                        p.Type,
                        p.Status,
                        p.Title,
                        p.Rationale,
                        p.PayloadJson,
                        p.SourceBriefId,
                        p.SourceMessageId,
                        p.CreatedAt,
                        p.RespondedAt
                    ),
                    cancellationToken
                );
            }
        }

        var dtos = createdEntities
            .Select(p => new CoachProposalDto(
                p.Id,
                p.Type,
                p.Status,
                p.Title,
                p.Rationale,
                p.PayloadJson,
                p.SourceBriefId,
                p.SourceMessageId,
                p.CreatedAt,
                p.RespondedAt
            ))
            .ToList();

        return new RampUpEvaluationResultDto(dtos.Count, dtos);
    }

    public async Task<int> RunScheduledNudgeAndRampPassAsync(
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    )
    {
        var userIds = await dbContext
            .UserCoachPreferences.AsNoTracking()
            .Select(p => p.UserId)
            .ToListAsync(cancellationToken);

        var nudgesSent = 0;
        var nowUtc = utcNow ?? DateTimeOffset.UtcNow;

        foreach (var userId in userIds)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var prefs = await preferencesService.GetAsync(userId, cancellationToken);
            var tz = CoachServiceHelpers.ResolveTimeZone(prefs.TimeZoneId);
            var localDt = TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime;
            var localDate = DateOnly.FromDateTime(localDt);
            var localTime = TimeOnly.FromDateTime(localDt);

            var checkIn = await dbContext
                .DailyCheckIns.AsNoTracking()
                .FirstOrDefaultAsync(
                    c => c.UserId == userId && c.LocalDate == localDate,
                    cancellationToken
                );

            var habits = await habitService.GetHabitsAsync(
                userId,
                includeArchived: false,
                referenceDate: localDate,
                cancellationToken: cancellationToken
            );

            var upcomingTodayBlocks = await dbContext
                .ScheduledBlocks.AsNoTracking()
                .Where(b =>
                    b.UserId == userId
                    && b.LocalDate == localDate
                    && b.Status != ScheduledBlockStatus.Skipped
                    && b.Status != ScheduledBlockStatus.Completed
                    && b.EndUtc > nowUtc
                )
                .Select(b => new { b.HabitId, b.RoutineStackId })
                .ToListAsync(cancellationToken);

            var upcomingHabitIds = upcomingTodayBlocks
                .Where(b => b.HabitId.HasValue)
                .Select(b => b.HabitId!.Value)
                .ToHashSet();

            var upcomingRoutineStackIds = upcomingTodayBlocks
                .Where(b => b.RoutineStackId.HasValue)
                .Select(b => b.RoutineStackId!.Value)
                .ToHashSet();

            var candidates = habits
                .Select(h => new HabitNudgeCandidate(
                    HabitId: h.Id,
                    Title: h.Title,
                    IsMutedForPush: h.IsMutedForPush,
                    IsScheduledToday: h.Adherence.IsScheduledToday,
                    HasLoggedToday: h.Adherence.TodayLog is not null,
                    IsNeverMissTwiceActive: h.Adherence.IsNeverMissTwiceActive,
                    HasUpcomingScheduledBlockToday: upcomingHabitIds.Contains(h.Id)
                        || (
                            h.RoutineStackId.HasValue
                            && upcomingRoutineStackIds.Contains(h.RoutineStackId.Value)
                        )
                ))
                .ToList();

            var dueNudges = CoachNudgeEvaluator.DetermineDueNudges(
                userId,
                localDate,
                localTime,
                prefs,
                hasMorningCheckInToday: !string.IsNullOrWhiteSpace(checkIn?.MorningIntention)
                    || checkIn?.MorningEnergyPulse is not null,
                hasEveningCheckInToday: !string.IsNullOrWhiteSpace(checkIn?.EveningReflection)
                    || checkIn?.EveningEnergyPulse is not null,
                candidates
            );

            foreach (var nudge in dueNudges)
            {
                var created = await notificationService.NotifyAsync(
                    new CreateNotificationInput(
                        UserId: userId,
                        Type: nudge.Type,
                        Title: nudge.Title,
                        Body: nudge.Body,
                        ActionUrl: nudge.ActionUrl,
                        DeduplicationKey: nudge.DeduplicationKey,
                        BridgeToWebPush: true
                    ),
                    cancellationToken
                );
                if (created)
                {
                    nudgesSent++;
                }
            }

            await EvaluateProgressiveRampUpsAsync(userId, cancellationToken);
        }

        return nudgesSent;
    }

    public async Task<string> ExportJsonAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await preferencesService.GetAsync(userId, cancellationToken);
        var lifeAreas = await dbContext
            .LifeAreas.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderBy(a => a.SortOrder)
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.IconName,
                a.ColorToken,
                a.IsArchived,
            })
            .ToListAsync(cancellationToken);

        var goals = await goalService.GetGoalsAsync(
            userId,
            includeArchived: true,
            cancellationToken: cancellationToken
        );

        var routines = await dbContext
            .RoutineStacks.AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderBy(r => r.SortOrder)
            .Select(r => new
            {
                r.Id,
                r.Name,
                r.Description,
                r.PreferredWindowStartLocal,
                r.PreferredWindowEndLocal,
                r.ScheduleAsSingleBlock,
                r.IsArchived,
            })
            .ToListAsync(cancellationToken);

        var habits = await habitService.GetHabitsAsync(
            userId,
            includeArchived: true,
            cancellationToken: cancellationToken
        );

        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Where(l => l.UserId == userId)
            .OrderByDescending(l => l.LocalDate)
            .Select(l => new
            {
                l.Id,
                l.HabitId,
                l.LocalDate,
                l.Status,
                l.LoggedValue,
                l.DurationSeconds,
                SlipReasonTags = CoachServiceHelpers.DeserializeTags(l.SlipReasonTagsJson),
                l.Note,
                l.CompletedAtUtc,
            })
            .ToListAsync(cancellationToken);

        var checkIns = await dbContext
            .DailyCheckIns.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.LocalDate)
            .Select(c => new
            {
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
            })
            .ToListAsync(cancellationToken);

        var vacationPasses = await habitService.GetVacationPassesAsync(userId, cancellationToken);

        var briefs = await dbContext
            .WeeklyCoachingBriefs.AsNoTracking()
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new
            {
                b.Id,
                b.WeekStartDate,
                b.WeekEndDate,
                b.SummaryMarkdown,
                b.UsedFallback,
                b.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        var archive = new
        {
            ExportedAtUtc = DateTimeOffset.UtcNow,
            Preferences = prefs,
            LifeAreas = lifeAreas,
            Goals = goals,
            RoutineStacks = routines,
            Habits = habits,
            HabitLogs = logs,
            DailyCheckIns = checkIns,
            VacationPasses = vacationPasses,
            WeeklyBriefs = briefs,
        };

        return JsonSerializer.Serialize(archive, ExportJsonOptions);
    }

    public async Task<string> ExportCsvAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var logs = await dbContext
            .HabitLogs.AsNoTracking()
            .Include(l => l.Habit)
            .Where(l => l.UserId == userId || l.LoggedByUserId == userId)
            .OrderByDescending(l => l.LocalDate)
            .ThenBy(l => l.Habit.Title)
            .ToListAsync(cancellationToken);

        var headers = new[]
        {
            "LocalDate",
            "HabitTitle",
            "HabitKind",
            "Status",
            "LoggedValue",
            "TargetUnit",
            "DurationSeconds",
            "SlipReasonTags",
            "Note",
            "CompletedAtUtc",
        };

        var rows = logs.Select(l =>
        {
            var tags = string.Join(";", CoachServiceHelpers.DeserializeTags(l.SlipReasonTagsJson));
            return (IReadOnlyList<string?>)
                [
                    l.LocalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    l.Habit.Title,
                    l.Habit.Kind.ToString(),
                    l.Status.ToString(),
                    l.LoggedValue?.ToString(CultureInfo.InvariantCulture),
                    l.Habit.TargetUnit,
                    l.DurationSeconds?.ToString(CultureInfo.InvariantCulture),
                    tags,
                    l.Note,
                    l.CompletedAtUtc?.ToString("O", CultureInfo.InvariantCulture),
                ];
        });

        return CsvExportFormatter.SerializeRows(headers, rows);
    }

    private static (DateOnly StartDate, DateOnly EndDate, int? EffectiveYear) ResolveHeatmapRange(
        DateOnly today,
        int clampedDays,
        int? year
    )
    {
        if (year.HasValue)
        {
            var resolvedYear = Math.Clamp(year.Value, 2000, today.Year);
            return (
                new DateOnly(resolvedYear, 1, 1),
                new DateOnly(resolvedYear, 12, 31),
                resolvedYear
            );
        }

        return (today.AddDays(-(clampedDays - 1)), today, null);
    }

    private async Task<List<Habit>> LoadScopedHabitsAsync(
        Guid userId,
        Guid? habitId,
        Guid? goalId,
        CancellationToken cancellationToken
    )
    {
        var query = dbContext
            .Habits.AsNoTracking()
            .Include(h => h.Goal)
            .Include(h => h.LifeArea)
            .Include(h => h.Shares)
            .Where(h =>
                (h.UserId != userId || !h.IsArchived)
                && (
                    h.UserId == userId
                    || h.Shares.Any(s =>
                        s.UserId == userId
                        && s.Status == ShareStatus.Accepted
                        && (habitId.HasValue || s.Role == ShareRole.Collaborator)
                    )
                )
            );

        if (habitId.HasValue)
        {
            query = query.Where(h => h.Id == habitId.Value);
        }
        else if (goalId.HasValue)
        {
            query = query.Where(h => h.GoalId == goalId.Value);
        }

        return await query.OrderBy(h => h.Title).ToListAsync(cancellationToken);
    }

    private async Task<(
        Dictionary<DateOnly, int> CompletionsByDate,
        int? MinCompletedYear,
        int IncludedGoalsCount
    )> LoadMilestoneScopeAsync(
        Guid userId,
        Guid? habitId,
        Guid? goalId,
        string timeZoneId,
        CancellationToken cancellationToken
    )
    {
        if (habitId.HasValue)
        {
            return ([], null, 0);
        }

        var goalsQuery = dbContext
            .Goals.AsNoTracking()
            .Where(g =>
                (
                    g.UserId == userId
                    || g.Shares.Any(s =>
                        s.UserId == userId
                        && s.Status == ShareStatus.Accepted
                        && (goalId.HasValue || s.Role == ShareRole.Collaborator)
                    )
                ) && (goalId.HasValue ? g.Id == goalId.Value : g.Status != GoalStatus.Archived)
            );

        var includedGoalsCount = await goalsQuery.CountAsync(cancellationToken);

        var milestoneTimestamps = await dbContext
            .GoalMilestones.AsNoTracking()
            .Where(m =>
                (
                    m.Goal.UserId == userId
                    || m.Goal.Shares.Any(s =>
                        s.UserId == userId
                        && s.Status == ShareStatus.Accepted
                        && (goalId.HasValue || s.Role == ShareRole.Collaborator)
                    )
                )
                && m.IsCompleted
                && m.CompletedAtUtc != null
                && (
                    goalId.HasValue
                        ? m.GoalId == goalId.Value
                        : m.Goal.Status != GoalStatus.Archived
                )
            )
            .Select(m => m.CompletedAtUtc!.Value)
            .ToListAsync(cancellationToken);

        var byDate = new Dictionary<DateOnly, int>();
        int? minYear = null;
        foreach (var utc in milestoneTimestamps)
        {
            var localDate = CoachServiceHelpers.ResolveUserLocalDate(timeZoneId, utc);
            byDate[localDate] = byDate.GetValueOrDefault(localDate) + 1;
            if (!minYear.HasValue || localDate.Year < minYear.Value)
            {
                minYear = localDate.Year;
            }
        }

        return (byDate, minYear, includedGoalsCount);
    }

    private static List<int> ComputeAvailableHeatmapYears(
        DateOnly today,
        int? minLogYear,
        int? minHabitStartYear,
        int? minMilestoneYear
    )
    {
        var minDataYear = today.Year;
        if (minLogYear.HasValue && minLogYear.Value < minDataYear)
        {
            minDataYear = minLogYear.Value;
        }
        if (minHabitStartYear.HasValue && minHabitStartYear.Value < minDataYear)
        {
            minDataYear = minHabitStartYear.Value;
        }
        if (minMilestoneYear.HasValue && minMilestoneYear.Value < minDataYear)
        {
            minDataYear = minMilestoneYear.Value;
        }

        var earliestYear = Math.Max(today.Year - 15, Math.Min(today.Year, minDataYear));
        return Enumerable.Range(earliestYear, today.Year - earliestYear + 1).Reverse().ToList();
    }

    private static Dictionary<Guid, IReadOnlyList<VacationWindow>> BuildVacationsByHabit(
        IReadOnlyList<Habit> habitEntities,
        IReadOnlyList<VacationPass> passes
    ) =>
        habitEntities.ToDictionary(
            h => h.Id,
            h =>
                (IReadOnlyList<VacationWindow>)
                    passes
                        .Where(p => p.AppliesToAllHabits || p.Habits.Any(vh => vh.HabitId == h.Id))
                        .Select(p => new VacationWindow(p.StartDate, p.EndDate))
                        .ToList()
        );

    private static List<HeatmapCellDto> BuildHeatmapCells(
        DateOnly heatmapStartDate,
        DateOnly heatmapEndDate,
        DateOnly today,
        IReadOnlyList<Habit> habitEntities,
        IReadOnlyDictionary<Guid, HabitScheduleSpec> specsByHabit,
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<DateOnly, HabitLogPoint>> logPointsByHabit,
        IReadOnlyDictionary<Guid, IReadOnlyList<VacationWindow>> vacationsByHabit,
        IReadOnlyDictionary<DateOnly, int> milestonesByDate
    )
    {
        var heatmapDays = heatmapEndDate.DayNumber - heatmapStartDate.DayNumber + 1;
        var heatmap = new List<HeatmapCellDto>(heatmapDays);

        for (var d = heatmapStartDate; d <= heatmapEndDate; d = d.AddDays(1))
        {
            if (d > today)
            {
                heatmap.Add(new HeatmapCellDto(d, "none", 0, 0, 0, 0, 0, 0, 0));
                continue;
            }

            var dayFull = 0;
            var dayMin = 0;
            var daySkip = 0;
            var daySlip = 0;
            var dayMiss = 0;
            var dayDue = 0;
            var dayMilestones = milestonesByDate.GetValueOrDefault(d, 0);

            foreach (var h in habitEntities)
            {
                var spec = specsByHabit[h.Id];
                var scheduled = AdherenceCalculator.IsScheduledOnDate(spec, d);
                var logDict = logPointsByHabit.GetValueOrDefault(h.Id, EmptyLogPoints);
                var eff = AdherenceCalculator.GetEffectiveStatusForDate(
                    spec,
                    logDict,
                    vacationsByHabit[h.Id],
                    d,
                    today
                );

                if (!scheduled && eff is null)
                {
                    continue;
                }

                if (eff == HabitLogStatus.PlannedSkip)
                {
                    daySkip++;
                    continue;
                }

                dayDue++;
                switch (eff)
                {
                    case HabitLogStatus.Full:
                        dayFull++;
                        break;
                    case HabitLogStatus.MinimumViable:
                        dayMin++;
                        break;
                    case HabitLogStatus.Slipped:
                        daySlip++;
                        break;
                    case HabitLogStatus.Missed:
                        dayMiss++;
                        break;
                    case null
                        when d < today
                            && scheduled
                            && h.CadenceType != HabitCadenceType.TimesPerWeek:
                        dayMiss++;
                        break;
                }
            }

            var level = DetermineHeatmapLevel(
                dayFull,
                dayMin,
                daySkip,
                daySlip,
                dayMiss,
                dayDue,
                dayMilestones
            );
            heatmap.Add(
                new HeatmapCellDto(
                    d,
                    level,
                    dayFull,
                    dayMin,
                    daySkip,
                    daySlip,
                    dayMiss,
                    dayDue,
                    dayMilestones
                )
            );
        }

        return heatmap;
    }

    private static string ClassifyTimeWindow(string? preferredWindowStartLocal)
    {
        if (
            string.IsNullOrWhiteSpace(preferredWindowStartLocal)
            || !TimeOnly.TryParseExact(
                preferredWindowStartLocal.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var t
            )
        )
        {
            return "Anytime";
        }

        if (t.Hour < 12)
        {
            return "Morning";
        }
        if (t.Hour < 14)
        {
            return "Midday";
        }
        if (t.Hour < 17)
        {
            return "Afternoon";
        }
        return "Evening";
    }

    private static string DetermineHeatmapLevel(
        int fullCount,
        int minCount,
        int skipCount,
        int slipCount,
        int missCount,
        int dueCount,
        int milestonesCompletedCount
    )
    {
        if (slipCount > 0 && fullCount == 0 && minCount == 0 && milestonesCompletedCount == 0)
        {
            return "slipped";
        }
        if (
            (
                dueCount > 0
                && fullCount >= dueCount
                && minCount == 0
                && slipCount == 0
                && missCount == 0
            ) || (dueCount == 0 && milestonesCompletedCount > 0 && slipCount == 0 && missCount == 0)
        )
        {
            return "full";
        }
        if (fullCount > 0 || minCount > 0 || milestonesCompletedCount > 0)
        {
            return "partial";
        }
        if (missCount > 0)
        {
            return "missed";
        }
        if (skipCount > 0)
        {
            return "rest";
        }
        return "none";
    }
}
