using System.Globalization;
using System.Text.Json;
using App.Core.Ai;
using App.Core.Analytics;
using App.Core.Coach;
using App.Core.Exceptions;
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
    ICoachRealtimeNotifier realtimeNotifier,
    ICoachAiService? coachAiService = null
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

        var logsByHabit = allLogs
            .GroupBy(l => l.HabitId)
            .ToDictionary(
                g => g.Key,
                g =>
                    g.GroupBy(x => x.LocalDate)
                        .ToDictionary(
                            dg => dg.Key,
                            dg => dg.OrderByDescending(l => l.ModifiedAt).First()
                        )
            );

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
                    kv.Value.GroupBy(x => x.LocalDate).ToDictionary(dg => dg.Key, dg => dg.Last())
        );

        // Current snapshot KPIs across scheduled habits (exclude Unscheduled checkbox habits from percentages)
        var scheduledHabits = habitEntities
            .Where(h => h.CadenceType != HabitCadenceType.Unscheduled)
            .ToList();
        var currentSnapshots = scheduledHabits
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

        // TimeOfDay + Weekday accumulation across selected window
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

        for (var d = startDate; d <= today; d = d.AddDays(1))
        {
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

                    var countAsDue =
                        scheduled && !(d == today && eff is null or HabitLogStatus.InProgress);
                    if (countAsDue || eff is not null)
                    {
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
            if (scheduledHabits.Count == 0)
            {
                trend.Add(new StrengthTrendPointDto(pt, 0, 0));
                continue;
            }

            var snaps = scheduledHabits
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
                        g.GroupBy(l => l.LocalDate)
                            .ToDictionary(
                                dg => dg.Key,
                                dg =>
                                {
                                    var latest = dg.OrderByDescending(l => l.ModifiedAt).First();
                                    return new HabitLogPoint(
                                        latest.LocalDate,
                                        latest.Status,
                                        latest.LoggedValue
                                    );
                                }
                            )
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
                    HasLoggedToday: h.Adherence.TodayLog is not null
                        && h.Adherence.TodayLog.Status != HabitLogStatus.InProgress,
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

            if (
                coachAiService is not null
                && CoachNudgeEvaluator.IsDueForMorningMotivation(localDate, localTime, prefs)
            )
            {
                try
                {
                    var morningRes = await coachAiService.TrySendMorningMotivationAsync(
                        userId,
                        localDate,
                        isTest: false,
                        cancellationToken
                    );
                    if (morningRes.Sent)
                    {
                        nudgesSent++;
                    }
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // Keep nudge pass resilient if morning motivation fails for one user.
                }
            }

            await EvaluateProgressiveRampUpsAsync(userId, cancellationToken);

            if (
                coachAiService is not null
                && prefs.AutoWeeklyBriefEnabled
                && localDt.DayOfWeek == DayOfWeek.Sunday
                && localTime >= new TimeOnly(18, 0)
                && prefs.LastAutoWeeklyBriefLocalDate != localDate
                && !CoachNudgeEvaluator.IsWithinQuietHours(
                    localTime,
                    prefs.QuietHoursStartLocal,
                    prefs.QuietHoursEndLocal
                )
            )
            {
                var hasAnyActivity =
                    habits.Count > 0
                    || await dbContext.Goals.AnyAsync(
                        g => g.UserId == userId && g.Status == GoalStatus.Active,
                        cancellationToken
                    );

                if (hasAnyActivity)
                {
                    try
                    {
                        var trackedPrefs = await dbContext.UserCoachPreferences.FirstOrDefaultAsync(
                            p => p.UserId == userId,
                            cancellationToken
                        );
                        if (trackedPrefs is not null)
                        {
                            trackedPrefs.LastAutoWeeklyBriefLocalDate = localDate;
                            await dbContext.SaveChangesAsync(cancellationToken);
                        }

                        await coachAiService.EnqueueWeeklyBriefAsync(userId, cancellationToken);
                    }
                    catch (Exception) when (!cancellationToken.IsCancellationRequested)
                    {
                        // Keep nudge pass resilient if brief generation fails for one user.
                    }
                }
            }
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

    public async Task<CoachImportResultDto> ImportJsonAsync(
        Guid userId,
        string archiveJson,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(archiveJson))
        {
            throw new DomainValidationException(
                "Archive JSON content is required.",
                "Invalid archive"
            );
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(archiveJson);
        }
        catch (JsonException ex)
        {
            throw new DomainValidationException(
                $"Invalid JSON archive: {ex.Message}",
                "Invalid archive"
            );
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new DomainValidationException(
                    "Archive root must be a JSON object.",
                    "Invalid archive"
                );
            }

            var root = doc.RootElement;
            var warnings = new List<string>();
            var skippedDuplicates = 0;

            var lifeAreasImported = 0;
            var goalsImported = 0;
            var milestonesImported = 0;
            var routinesImported = 0;
            var habitsImported = 0;
            var logsImported = 0;
            var passesImported = 0;

            // Load existing owner records for idempotent merging
            var existingAreas = await dbContext
                .LifeAreas.Where(a => a.UserId == userId)
                .ToListAsync(cancellationToken);
            var areaByName = existingAreas
                .GroupBy(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var areaIdMap = new Dictionary<Guid, Guid>();

            if (TryGetArray(root, "lifeAreas", out var areasEl))
            {
                foreach (var item in areasEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var name = TryGetString(item, "name")?.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var oldId = TryGetGuid(item, "id");
                    if (areaByName.TryGetValue(name, out var existing))
                    {
                        skippedDuplicates++;
                        if (oldId.HasValue)
                        {
                            areaIdMap[oldId.Value] = existing.Id;
                        }
                        continue;
                    }

                    var entity = new LifeArea
                    {
                        Id = Guid.NewGuid(),
                        UserId = userId,
                        Name = Truncate(name, 80),
                        IconName = Truncate(TryGetString(item, "iconName") ?? "category", 60),
                        ColorToken = Truncate(TryGetString(item, "colorToken") ?? "primary", 40),
                        SortOrder =
                            TryGetInt(item, "sortOrder") ?? existingAreas.Count + lifeAreasImported,
                        IsArchived = TryGetBool(item, "isArchived") ?? false,
                    };
                    dbContext.LifeAreas.Add(entity);
                    areaByName[name] = entity;
                    if (oldId.HasValue)
                    {
                        areaIdMap[oldId.Value] = entity.Id;
                    }
                    lifeAreasImported++;
                }
            }

            var existingGoals = await dbContext
                .Goals.Include(g => g.Milestones)
                .Where(g => g.UserId == userId)
                .ToListAsync(cancellationToken);
            var goalByKey = existingGoals
                .GroupBy(g => (Title: g.Title.Trim().ToLowerInvariant(), g.TargetDate))
                .ToDictionary(g => g.Key, g => g.First());
            var goalIdMap = new Dictionary<Guid, Guid>();

            if (TryGetArray(root, "goals", out var goalsEl))
            {
                foreach (var item in goalsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var title = TryGetString(item, "title")?.Trim();
                    if (string.IsNullOrWhiteSpace(title))
                    {
                        continue;
                    }

                    var oldId = TryGetGuid(item, "id");
                    var targetDate = TryGetDateOnly(item, "targetDate");
                    var key = (Title: title.ToLowerInvariant(), targetDate);

                    Goal targetGoal;
                    if (goalByKey.TryGetValue(key, out var existingGoal))
                    {
                        skippedDuplicates++;
                        targetGoal = existingGoal;
                    }
                    else
                    {
                        var mappedAreaId =
                            TryGetGuid(item, "lifeAreaId") is Guid srcAreaId
                            && areaIdMap.TryGetValue(srcAreaId, out var newAreaId)
                                ? newAreaId
                                : (Guid?)null;

                        targetGoal = new Goal
                        {
                            Id = Guid.NewGuid(),
                            UserId = userId,
                            LifeAreaId = mappedAreaId,
                            Title = Truncate(title, 200),
                            Description = TruncateNullable(TryGetString(item, "description"), 2000),
                            WhyStatement = TruncateNullable(
                                TryGetString(item, "whyStatement"),
                                1000
                            ),
                            Status = TryGetEnum(item, "status", GoalStatus.Active),
                            TargetDate = targetDate,
                            TargetValue = TryGetDecimal(item, "targetValue"),
                            TargetUnit = TruncateNullable(TryGetString(item, "targetUnit"), 40),
                            CurrentValue = TryGetDecimal(item, "currentValue"),
                            SortOrder = TryGetInt(item, "sortOrder") ?? 0,
                        };
                        dbContext.Goals.Add(targetGoal);
                        goalByKey[key] = targetGoal;
                        goalsImported++;
                    }

                    if (oldId.HasValue)
                    {
                        goalIdMap[oldId.Value] = targetGoal.Id;
                    }

                    if (TryGetArray(item, "milestones", out var milestonesEl))
                    {
                        var existingMsTitles = targetGoal
                            .Milestones.Select(m => m.Title.Trim())
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);

                        foreach (var msEl in milestonesEl.EnumerateArray())
                        {
                            if (msEl.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }
                            var msTitle = TryGetString(msEl, "title")?.Trim();
                            if (string.IsNullOrWhiteSpace(msTitle))
                            {
                                continue;
                            }

                            if (!existingMsTitles.Add(msTitle))
                            {
                                skippedDuplicates++;
                                continue;
                            }

                            var isCompleted = TryGetBool(msEl, "isCompleted") ?? false;
                            var ms = new GoalMilestone
                            {
                                Id = Guid.NewGuid(),
                                GoalId = targetGoal.Id,
                                Title = Truncate(msTitle, 200),
                                Notes = TruncateNullable(TryGetString(msEl, "notes"), 1000),
                                DueDate = TryGetDateOnly(msEl, "dueDate"),
                                EstimatedMinutes = TryGetInt(msEl, "estimatedMinutes"),
                                SortOrder = TryGetInt(msEl, "sortOrder") ?? 0,
                                IsCompleted = isCompleted,
                                CompletedAtUtc = isCompleted
                                    ? (
                                        TryGetDateTimeOffset(msEl, "completedAtUtc")
                                        ?? DateTimeOffset.UtcNow
                                    )
                                    : null,
                            };
                            dbContext.GoalMilestones.Add(ms);
                            targetGoal.Milestones.Add(ms);
                            milestonesImported++;
                        }
                    }
                }
            }

            var existingRoutines = await dbContext
                .RoutineStacks.Where(r => r.UserId == userId)
                .ToListAsync(cancellationToken);
            var routineByName = existingRoutines
                .GroupBy(r => r.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var routineIdMap = new Dictionary<Guid, Guid>();

            if (TryGetArray(root, "routineStacks", out var routinesEl))
            {
                foreach (var item in routinesEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var name = TryGetString(item, "name")?.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var oldId = TryGetGuid(item, "id");
                    if (routineByName.TryGetValue(name, out var existing))
                    {
                        skippedDuplicates++;
                        if (oldId.HasValue)
                        {
                            routineIdMap[oldId.Value] = existing.Id;
                        }
                        continue;
                    }

                    var routine = new RoutineStack
                    {
                        Id = Guid.NewGuid(),
                        UserId = userId,
                        Name = Truncate(name, 120),
                        Description = TruncateNullable(TryGetString(item, "description"), 500),
                        PreferredWindowStartLocal = TruncateNullable(
                            TryGetString(item, "preferredWindowStartLocal"),
                            5
                        ),
                        PreferredWindowEndLocal = TruncateNullable(
                            TryGetString(item, "preferredWindowEndLocal"),
                            5
                        ),
                        ScheduleAsSingleBlock = TryGetBool(item, "scheduleAsSingleBlock") ?? true,
                        IsArchived = TryGetBool(item, "isArchived") ?? false,
                        SortOrder =
                            TryGetInt(item, "sortOrder")
                            ?? existingRoutines.Count + routinesImported,
                    };
                    dbContext.RoutineStacks.Add(routine);
                    routineByName[name] = routine;
                    if (oldId.HasValue)
                    {
                        routineIdMap[oldId.Value] = routine.Id;
                    }
                    routinesImported++;
                }
            }

            var existingHabits = await dbContext
                .Habits.Where(h => h.UserId == userId)
                .ToListAsync(cancellationToken);
            var habitByTitle = existingHabits
                .GroupBy(h => h.Title.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var habitIdMap = new Dictionary<Guid, Guid>();
            var pendingAnchorLinks = new List<(Habit Entity, Guid OldAnchorId)>();

            if (TryGetArray(root, "habits", out var habitsEl))
            {
                foreach (var item in habitsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var title = TryGetString(item, "title")?.Trim();
                    if (string.IsNullOrWhiteSpace(title))
                    {
                        continue;
                    }

                    var oldId = TryGetGuid(item, "id");
                    if (habitByTitle.TryGetValue(title, out var existing))
                    {
                        skippedDuplicates++;
                        if (oldId.HasValue)
                        {
                            habitIdMap[oldId.Value] = existing.Id;
                        }
                        continue;
                    }

                    Guid? mappedGoalId =
                        TryGetGuid(item, "goalId") is Guid srcGoalId
                        && goalIdMap.TryGetValue(srcGoalId, out var newGoalId)
                            ? newGoalId
                            : null;
                    Guid? mappedAreaId =
                        TryGetGuid(item, "lifeAreaId") is Guid srcAreaId
                        && areaIdMap.TryGetValue(srcAreaId, out var newAreaId)
                            ? newAreaId
                            : null;
                    Guid? mappedRoutineId =
                        TryGetGuid(item, "routineStackId") is Guid srcRoutineId
                        && routineIdMap.TryGetValue(srcRoutineId, out var newRoutineId)
                            ? newRoutineId
                            : null;

                    var windows = new List<HabitPreferredWindowDto>();
                    if (TryGetArray(item, "preferredWindows", out var windowsEl))
                    {
                        foreach (var w in windowsEl.EnumerateArray())
                        {
                            var s = TryGetString(w, "startLocal");
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                windows.Add(
                                    new HabitPreferredWindowDto(s, TryGetString(w, "endLocal"))
                                );
                            }
                        }
                    }

                    var prefStart =
                        windows.FirstOrDefault()?.StartLocal
                        ?? TruncateNullable(TryGetString(item, "preferredWindowStartLocal"), 5);
                    var prefEnd =
                        windows.FirstOrDefault()?.EndLocal
                        ?? TruncateNullable(TryGetString(item, "preferredWindowEndLocal"), 5);

                    var cadence = TryGetEnum(item, "cadenceType", HabitCadenceType.Daily);
                    var habitEntity = new Habit
                    {
                        Id = Guid.NewGuid(),
                        UserId = userId,
                        GoalId = mappedGoalId,
                        LifeAreaId = mappedAreaId,
                        RoutineStackId = mappedRoutineId,
                        RoutineOrder = TryGetInt(item, "routineOrder"),
                        Title = Truncate(title, 200),
                        Description = TruncateNullable(TryGetString(item, "description"), 1500),
                        Kind = TryGetEnum(item, "kind", HabitKind.Build),
                        CadenceType = cadence,
                        WeekdaysMask = TryGetInt(item, "weekdaysMask") ?? CoachWeekdayMask.AllDays,
                        TimesPerWeekTarget = TryGetInt(item, "timesPerWeekTarget"),
                        EveryNDaysInterval = TryGetInt(item, "everyNDaysInterval"),
                        RecurrenceInterval = TryGetInt(item, "recurrenceInterval"),
                        RecurrenceDayOfMonth = TryGetInt(item, "recurrenceDayOfMonth"),
                        RecurrenceMonthOfYear = TryGetInt(item, "recurrenceMonthOfYear"),
                        RecurrenceMonthlyPattern = TryGetNullableEnum<RecurrenceMonthlyPattern>(
                            item,
                            "recurrenceMonthlyPattern"
                        ),
                        RecurrenceMonthlyOrdinal = TryGetNullableEnum<RecurrenceMonthlyOrdinal>(
                            item,
                            "recurrenceMonthlyOrdinal"
                        ),
                        RecurrenceMonthlyDayType = TryGetNullableEnum<RecurrenceMonthlyDayType>(
                            item,
                            "recurrenceMonthlyDayType"
                        ),
                        StartDate =
                            TryGetDateOnly(item, "startDate")
                            ?? DateOnly.FromDateTime(DateTime.UtcNow),
                        TargetValue = TryGetDecimal(item, "targetValue"),
                        TargetUnit = TruncateNullable(TryGetString(item, "targetUnit"), 40),
                        MinimumViableTitle = TruncateNullable(
                            TryGetString(item, "minimumViableTitle"),
                            200
                        ),
                        MinimumViableTarget = TryGetDecimal(item, "minimumViableTarget"),
                        MaxAllowedValue = TryGetDecimal(item, "maxAllowedValue"),
                        AutoCleanMode = TryGetBool(item, "autoCleanMode") ?? false,
                        CueText = TruncateNullable(TryGetString(item, "cueText"), 250),
                        IfThenPlan = TruncateNullable(TryGetString(item, "ifThenPlan"), 500),
                        WhyStatement = TruncateNullable(TryGetString(item, "whyStatement"), 1000),
                        PreferredWindowStartLocal = prefStart,
                        PreferredWindowEndLocal = prefEnd,
                        PreferredWindowsJson = CoachServiceHelpers.SerializePreferredWindows(
                            windows
                        ),
                        EstimatedMinutes = TryGetInt(item, "estimatedMinutes") ?? 20,
                        BufferMinutes = TryGetInt(item, "bufferMinutes") ?? 5,
                        AutoScheduleEnabled =
                            cadence != HabitCadenceType.Unscheduled
                            && (TryGetBool(item, "autoScheduleEnabled") ?? false),
                        RampEnabled = TryGetBool(item, "rampEnabled") ?? false,
                        RampStepDelta = TryGetDecimal(item, "rampStepDelta"),
                        RampIntervalWeeks = TryGetInt(item, "rampIntervalWeeks"),
                        RampMaxTarget = TryGetDecimal(item, "rampMaxTarget"),
                        IsMutedForPush = TryGetBool(item, "isMutedForPush") ?? false,
                        IsArchived = TryGetBool(item, "isArchived") ?? false,
                    };

                    dbContext.Habits.Add(habitEntity);
                    habitByTitle[title] = habitEntity;
                    if (oldId.HasValue)
                    {
                        habitIdMap[oldId.Value] = habitEntity.Id;
                    }
                    if (TryGetGuid(item, "stackedAfterHabitId") is Guid oldAnchorId)
                    {
                        pendingAnchorLinks.Add((habitEntity, oldAnchorId));
                    }
                    habitsImported++;
                }

                foreach (var (entity, oldAnchorId) in pendingAnchorLinks)
                {
                    if (
                        habitIdMap.TryGetValue(oldAnchorId, out var newAnchorId)
                        && newAnchorId != entity.Id
                    )
                    {
                        entity.StackedAfterHabitId = newAnchorId;
                    }
                }
            }

            if (TryGetArray(root, "habitLogs", out var logsEl))
            {
                var targetHabitIds = habitIdMap.Values.Distinct().ToList();
                var existingLogKeys =
                    targetHabitIds.Count == 0
                        ? new HashSet<(Guid HabitId, DateOnly LocalDate)>()
                        : (
                            await dbContext
                                .HabitLogs.AsNoTracking()
                                .Where(l =>
                                    l.UserId == userId && targetHabitIds.Contains(l.HabitId)
                                )
                                .Select(l => new { l.HabitId, l.LocalDate })
                                .ToListAsync(cancellationToken)
                        )
                            .Select(x => (x.HabitId, x.LocalDate))
                            .ToHashSet();

                foreach (var item in logsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var srcHabitId = TryGetGuid(item, "habitId");
                    var localDate = TryGetDateOnly(item, "localDate");
                    if (!srcHabitId.HasValue || !localDate.HasValue)
                    {
                        continue;
                    }

                    if (!habitIdMap.TryGetValue(srcHabitId.Value, out var targetHabitId))
                    {
                        warnings.Add(
                            $"Skipped log on {localDate.Value:yyyy-MM-dd}: unmapped habit."
                        );
                        continue;
                    }

                    if (!existingLogKeys.Add((targetHabitId, localDate.Value)))
                    {
                        skippedDuplicates++;
                        continue;
                    }

                    var tags = new List<string>();
                    if (TryGetArray(item, "slipReasonTags", out var tagsEl))
                    {
                        foreach (var t in tagsEl.EnumerateArray())
                        {
                            if (t.ValueKind == JsonValueKind.String && t.GetString() is { } tag)
                            {
                                tags.Add(tag);
                            }
                        }
                    }

                    var logEntity = new HabitLog
                    {
                        Id = Guid.NewGuid(),
                        UserId = userId,
                        HabitId = targetHabitId,
                        LocalDate = localDate.Value,
                        Status = TryGetEnum(item, "status", HabitLogStatus.Full),
                        LoggedValue = TryGetDecimal(item, "loggedValue"),
                        DurationSeconds = TryGetInt(item, "durationSeconds"),
                        SlipReasonTagsJson = CoachServiceHelpers.SerializeTags(tags),
                        Note = TruncateNullable(TryGetString(item, "note"), 1000),
                        CompletedAtUtc = TryGetDateTimeOffset(item, "completedAtUtc"),
                        LoggedByUserId = userId,
                    };
                    dbContext.HabitLogs.Add(logEntity);
                    logsImported++;
                }
            }

            if (TryGetArray(root, "vacationPasses", out var passesEl))
            {
                var existingPasses = await dbContext
                    .VacationPasses.Where(v => v.UserId == userId)
                    .Select(v => new
                    {
                        v.Title,
                        v.StartDate,
                        v.EndDate,
                    })
                    .ToListAsync(cancellationToken);
                var existingPassKeys = existingPasses
                    .Select(v => (Title: v.Title.Trim().ToLowerInvariant(), v.StartDate, v.EndDate))
                    .ToHashSet();

                foreach (var item in passesEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    var title = TryGetString(item, "title")?.Trim();
                    var start = TryGetDateOnly(item, "startDate");
                    var end = TryGetDateOnly(item, "endDate");
                    if (
                        string.IsNullOrWhiteSpace(title)
                        || !start.HasValue
                        || !end.HasValue
                        || end < start
                    )
                    {
                        continue;
                    }

                    var key = (Title: title.ToLowerInvariant(), start.Value, end.Value);
                    if (!existingPassKeys.Add(key))
                    {
                        skippedDuplicates++;
                        continue;
                    }

                    var appliesAll = TryGetBool(item, "appliesToAllHabits") ?? true;
                    var mappedHabitIds = new List<Guid>();
                    if (!appliesAll && TryGetArray(item, "habitIds", out var hidEl))
                    {
                        foreach (var hItem in hidEl.EnumerateArray())
                        {
                            if (
                                hItem.ValueKind == JsonValueKind.String
                                && Guid.TryParse(hItem.GetString(), out var oldHId)
                                && habitIdMap.TryGetValue(oldHId, out var mappedHId)
                            )
                            {
                                mappedHabitIds.Add(mappedHId);
                            }
                        }
                    }

                    if (!appliesAll && mappedHabitIds.Count == 0)
                    {
                        warnings.Add($"Skipped vacation pass '{title}': no matching habits found.");
                        continue;
                    }

                    var pass = new VacationPass
                    {
                        Id = Guid.NewGuid(),
                        UserId = userId,
                        Title = Truncate(title, 120),
                        StartDate = start.Value,
                        EndDate = end.Value,
                        AppliesToAllHabits = appliesAll,
                    };
                    foreach (var mh in mappedHabitIds.Distinct())
                    {
                        pass.Habits.Add(
                            new VacationPassHabit { VacationPassId = pass.Id, HabitId = mh }
                        );
                    }
                    dbContext.VacationPasses.Add(pass);
                    passesImported++;
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            if (goalsImported > 0 || milestonesImported > 0)
            {
                await realtimeNotifier.NotifyUserAsync(
                    userId,
                    CoachRealtimeEvents.GoalChanged,
                    new { Imported = true },
                    cancellationToken
                );
            }

            if (habitsImported > 0 || logsImported > 0 || passesImported > 0)
            {
                await realtimeNotifier.NotifyUserAsync(
                    userId,
                    CoachRealtimeEvents.HabitChanged,
                    new { Imported = true },
                    cancellationToken
                );
            }

            return new CoachImportResultDto(
                lifeAreasImported,
                goalsImported,
                milestonesImported,
                routinesImported,
                habitsImported,
                logsImported,
                passesImported,
                skippedDuplicates,
                warnings.Take(20).ToList()
            );
        }
    }

    private static bool TryGetPropertyIgnoreCase(
        JsonElement obj,
        string name,
        out JsonElement value
    )
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool TryGetArray(JsonElement obj, string name, out JsonElement array) =>
        TryGetPropertyIgnoreCase(obj, name, out array) && array.ValueKind == JsonValueKind.Array;

    private static string? TryGetString(JsonElement obj, string name) =>
        TryGetPropertyIgnoreCase(obj, name, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;

    private static Guid? TryGetGuid(JsonElement obj, string name) =>
        TryGetString(obj, name) is { } s && Guid.TryParse(s, out var g) ? g : null;

    private static bool? TryGetBool(JsonElement obj, string name) =>
        TryGetPropertyIgnoreCase(obj, name, out var val)
        && val.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? val.GetBoolean()
            : null;

    private static int? TryGetInt(JsonElement obj, string name) =>
        TryGetPropertyIgnoreCase(obj, name, out var val)
        && val.ValueKind == JsonValueKind.Number
        && val.TryGetInt32(out var i)
            ? i
            : null;

    private static decimal? TryGetDecimal(JsonElement obj, string name) =>
        TryGetPropertyIgnoreCase(obj, name, out var val)
        && val.ValueKind == JsonValueKind.Number
        && val.TryGetDecimal(out var d)
            ? d
            : null;

    private static DateOnly? TryGetDateOnly(JsonElement obj, string name) =>
        TryGetString(obj, name) is { } s
        && DateOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;

    private static DateTimeOffset? TryGetDateTimeOffset(JsonElement obj, string name) =>
        TryGetString(obj, name) is { } s
        && DateTimeOffset.TryParse(
            s,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var dto
        )
            ? dto
            : null;

    private static TEnum TryGetEnum<TEnum>(JsonElement obj, string name, TEnum fallback)
        where TEnum : struct, Enum
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var val))
        {
            return fallback;
        }
        if (
            val.ValueKind == JsonValueKind.String
            && Enum.TryParse<TEnum>(val.GetString(), ignoreCase: true, out var parsed)
        )
        {
            return parsed;
        }
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var num))
        {
            var cast = (TEnum)Enum.ToObject(typeof(TEnum), num);
            if (Enum.IsDefined(cast))
            {
                return cast;
            }
        }
        return fallback;
    }

    private static TEnum? TryGetNullableEnum<TEnum>(JsonElement obj, string name)
        where TEnum : struct, Enum
    {
        if (
            !TryGetPropertyIgnoreCase(obj, name, out var val)
            || val.ValueKind == JsonValueKind.Null
        )
        {
            return null;
        }
        if (
            val.ValueKind == JsonValueKind.String
            && Enum.TryParse<TEnum>(val.GetString(), ignoreCase: true, out var parsed)
        )
        {
            return parsed;
        }
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var num))
        {
            var cast = (TEnum)Enum.ToObject(typeof(TEnum), num);
            if (Enum.IsDefined(cast))
            {
                return cast;
            }
        }
        return null;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static string? TruncateNullable(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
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
                    case HabitLogStatus.InProgress
                        when d < today
                            && scheduled
                            && h.CadenceType != HabitCadenceType.TimesPerWeek:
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
