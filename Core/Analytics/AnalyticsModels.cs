using System.ComponentModel.DataAnnotations;
using App.Core.Ai;
using App.Core.Coach;

namespace App.Core.Analytics;

public sealed record HeatmapCellDto(
    DateOnly Date,
    string Level,
    int FullCount,
    int MinimumViableCount,
    int PlannedSkipCount,
    int SlippedCount,
    int MissedCount,
    int DueCount,
    int MilestonesCompletedCount = 0
);

public sealed record ConsistencyHeatmapDto(
    DateOnly StartDate,
    DateOnly EndDate,
    int? Year,
    IReadOnlyList<int> AvailableYears,
    int IncludedHabitsCount,
    int IncludedGoalsCount,
    IReadOnlyList<HeatmapCellDto> Cells
);

public sealed record StrengthTrendPointDto(
    DateOnly Date,
    double Rolling30DayRate,
    double AverageHabitStrength
);

public sealed record FrictionBreakdownItemDto(string Tag, int Count, double Percentage);

public sealed record TimeOfDayBreakdownItemDto(
    string Window,
    int DueCount,
    int CompletedCount,
    double CompletionRate
);

public sealed record WeekdayBreakdownItemDto(
    string DayName,
    int DueCount,
    int CompletedCount,
    double CompletionRate
);

public sealed record GoalTimelineSummaryDto(
    Guid GoalId,
    string Title,
    GoalStatus Status,
    DateOnly? TargetDate,
    int TotalMilestones,
    int CompletedMilestones,
    double ProgressPercent
);

public sealed record HabitAnalyticsOverviewDto(
    DateOnly StartDate,
    DateOnly EndDate,
    int ActiveHabitsCount,
    double OverallRolling30DayRate,
    double OverallRolling90DayRate,
    double AverageHabitStrength,
    int TotalCompletions,
    int TotalMinimumViable,
    int TotalSlips,
    IReadOnlyList<HeatmapCellDto> Heatmap,
    IReadOnlyList<StrengthTrendPointDto> Trend,
    IReadOnlyList<FrictionBreakdownItemDto> FrictionTags,
    IReadOnlyList<TimeOfDayBreakdownItemDto> ByTimeOfDay,
    IReadOnlyList<WeekdayBreakdownItemDto> ByWeekday,
    IReadOnlyList<GoalTimelineSummaryDto> GoalTimelines,
    DateOnly HeatmapStartDate,
    DateOnly HeatmapEndDate,
    int? HeatmapYear,
    IReadOnlyList<int> AvailableHeatmapYears
);

public sealed record RampUpEvaluationResultDto(
    int ProposalsCreated,
    IReadOnlyList<CoachProposalDto> Proposals
);

public sealed record CoachArchiveImportRequest([Required] string ArchiveJson);

public sealed record CoachImportResultDto(
    int LifeAreasImported,
    int GoalsImported,
    int MilestonesImported,
    int RoutineStacksImported,
    int HabitsImported,
    int HabitLogsImported,
    int VacationPassesImported,
    int SkippedDuplicates,
    IReadOnlyList<string> Warnings
);

public interface IAnalyticsService
{
    Task<HabitAnalyticsOverviewDto> GetOverviewAsync(
        Guid userId,
        int days = 90,
        Guid? habitId = null,
        Guid? goalId = null,
        int? heatmapYear = null,
        CancellationToken cancellationToken = default
    );

    Task<ConsistencyHeatmapDto> GetHeatmapAsync(
        Guid userId,
        int days = 365,
        Guid? habitId = null,
        Guid? goalId = null,
        int? year = null,
        CancellationToken cancellationToken = default
    );

    Task<RampUpEvaluationResultDto> EvaluateProgressiveRampUpsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<int> RunScheduledNudgeAndRampPassAsync(
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    );

    Task<string> ExportJsonAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<string> ExportCsvAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<CoachImportResultDto> ImportJsonAsync(
        Guid userId,
        string archiveJson,
        CancellationToken cancellationToken = default
    );
}
