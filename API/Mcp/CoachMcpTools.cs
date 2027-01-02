using System.ComponentModel;
using System.Security.Claims;
using App.Core.Ai;
using App.Core.Analytics;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Interfaces;
using App.Core.Scheduling;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class CoachMcpTools(
    ITodayService todayService,
    IHabitService habitService,
    IGoalService goalService,
    IScheduleService scheduleService,
    ICoachAiService coachAiService,
    IAnalyticsService analyticsService,
    IUserContext userContext
)
{
    private Guid CurrentUserId => Guid.Parse(userContext.UserId);

    [McpServerTool(
        Name = "get_today_plan",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get today's Coach plan including active goals, summary counts, Never-Miss-Twice habits, routines, scheduled habits, anytime checkbox habits, and due milestones."
    )]
    public Task<CallToolResult> GetTodayPlanAsync(
        [Description("Optional local date in yyyy-MM-dd format (defaults to user's today)")]
            string? date = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                DateOnly? parsedDate = ParseOptionalDate(date, nameof(date));
                return await todayService.GetTodayPlanAsync(
                    CurrentUserId,
                    parsedDate,
                    cancellationToken
                );
            }
        );

    [McpServerTool(
        Name = "get_habits",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List habits belonging to the authenticated user with adherence stats.")]
    public Task<CallToolResult> GetHabitsAsync(
        [Description("Include archived habits (default false)")] bool includeArchived = false,
        [Description("Optional goal ID filter")] Guid? goalId = null,
        [Description("Optional life area ID filter")] Guid? lifeAreaId = null,
        [Description("Optional kind filter: Build, QuitAvoid, or Quantitative")]
            HabitKind? kind = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await habitService.GetHabitsAsync(
                    CurrentUserId,
                    includeArchived,
                    lifeAreaId,
                    goalId,
                    kind,
                    null,
                    cancellationToken
                )
        );

    [McpServerTool(
        Name = "create_or_update_habit",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Create a new habit or update an existing habit when habitId is provided.")]
    public Task<CallToolResult> CreateOrUpdateHabitAsync(
        [Description("Habit title (max 200 chars)")] string title,
        [Description("Build, QuitAvoid, or Quantitative")] HabitKind kind = HabitKind.Build,
        [Description("Existing habit ID to update (omit to create new)")] Guid? habitId = null,
        [Description("Optional goal ID to link this habit to")] Guid? goalId = null,
        [Description("Optional life area ID")] Guid? lifeAreaId = null,
        [Description(
            "Cadence: Unscheduled, Daily, SpecificWeekdays, EveryNWeeks, TimesPerWeek, EveryNDays, Monthly, or Yearly"
        )]
            HabitCadenceType cadenceType = HabitCadenceType.Daily,
        [Description("Weekday bitmask (Mon=1..Sun=64, default 127)")] int? weekdaysMask = null,
        [Description("Times per week target (1-7) for TimesPerWeek cadence")]
            int? timesPerWeekTarget = null,
        [Description("Interval in days (2-365) for EveryNDays cadence")]
            int? everyNDaysInterval = null,
        [Description(
            "Interval for EveryNWeeks (1-52), Monthly (1-24), or Yearly (1-10) recurrence"
        )]
            int? recurrenceInterval = null,
        [Description("Day of month (1-31) for Monthly/Yearly DayOfMonth pattern")]
            int? recurrenceDayOfMonth = null,
        [Description("Month of year (1-12) for Yearly cadence")] int? recurrenceMonthOfYear = null,
        [Description("Monthly/Yearly pattern: DayOfMonth, OrdinalWeekday, or LastDayOfMonth")]
            RecurrenceMonthlyPattern? recurrenceMonthlyPattern = null,
        [Description("Ordinal for OrdinalWeekday pattern: First, Second, Third, Fourth, or Last")]
            RecurrenceMonthlyOrdinal? recurrenceMonthlyOrdinal = null,
        [Description(
            "Day type for OrdinalWeekday pattern: Sunday..Saturday, Weekday, or WeekendDay"
        )]
            RecurrenceMonthlyDayType? recurrenceMonthlyDayType = null,
        [Description("Numeric target value for Quantitative habits")] decimal? targetValue = null,
        [Description("Unit label (e.g. minutes, pages, glasses)")] string? targetUnit = null,
        [Description("Fallback Minimum Viable version title for hard days")]
            string? minimumViableTitle = null,
        [Description("Daily cap for QuitAvoid habits (null = zero tolerance)")]
            decimal? maxAllowedValue = null,
        [Description("Passive clean-unless-slip mode for QuitAvoid habits")]
            bool autoCleanMode = false,
        [Description("Routine cue text (e.g. After morning coffee)")] string? cueText = null,
        [Description("If-Then obstacle rescue plan")] string? ifThenPlan = null,
        [Description("Personal why statement")] string? whyStatement = null,
        [Description("Estimated duration in minutes (5-480)")] int? estimatedMinutes = 20,
        [Description(
            "Optional list of preferred local time windows in priority order (max 6), e.g. [{startLocal:'06:30',endLocal:'08:00'},{startLocal:'21:00',endLocal:'22:30'}]"
        )]
            IReadOnlyList<HabitPreferredWindowDto>? preferredWindows = null,
        [Description(
            "Google Calendar reminder override: Default, Custom, or None (omit/null to inherit from linked goal)"
        )]
            CalendarReminderMode? calendarReminderMode = null,
        [Description(
            "Minutes before event start for a Custom Google Calendar popup reminder (0-40320)"
        )]
            int? calendarReminderMinutes = null,
        [Description("Sharing mode for shared habits: Independent or SharedCompletion")]
            HabitSharingMode? sharingMode = null,
        [Description(
            "Optional secondary writable Google Calendar ID for this habit (pass 'default' or 'inherit' to clear back to inheriting/Coach; omit when updating to preserve the existing value)"
        )]
            string? targetCalendarId = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(title))
                {
                    throw new DomainValidationException(
                        "Habit title cannot be empty.",
                        "Invalid title"
                    );
                }

                HabitDto? existing = null;
                if (habitId.HasValue)
                {
                    existing =
                        await habitService.GetHabitByIdAsync(
                            CurrentUserId,
                            habitId.Value,
                            null,
                            cancellationToken
                        ) ?? throw new NotFoundException($"Habit '{habitId.Value}' was not found.");
                }

                var resolvedHabitReminderMode =
                    calendarReminderMode
                    ?? (calendarReminderMinutes.HasValue ? CalendarReminderMode.Custom : null);

                var resolvedTargetCalendarId =
                    targetCalendarId is null ? existing?.TargetCalendarId
                    : string.Equals(
                        targetCalendarId.Trim(),
                        "default",
                        StringComparison.OrdinalIgnoreCase
                    )
                    || string.Equals(
                        targetCalendarId.Trim(),
                        "inherit",
                        StringComparison.OrdinalIgnoreCase
                    )
                        ? null
                    : targetCalendarId.Trim();

                var req = new UpsertHabitRequest(
                    Title: title.Trim(),
                    Kind: kind,
                    GoalId: goalId,
                    LifeAreaId: lifeAreaId,
                    CadenceType: cadenceType,
                    WeekdaysMask: weekdaysMask ?? CoachWeekdayMask.AllDays,
                    TimesPerWeekTarget: timesPerWeekTarget,
                    EveryNDaysInterval: everyNDaysInterval,
                    TargetValue: targetValue,
                    TargetUnit: targetUnit,
                    MinimumViableTitle: minimumViableTitle,
                    MaxAllowedValue: maxAllowedValue,
                    AutoCleanMode: autoCleanMode,
                    CueText: cueText,
                    IfThenPlan: ifThenPlan,
                    WhyStatement: whyStatement,
                    EstimatedMinutes: estimatedMinutes,
                    PreferredWindows: preferredWindows,
                    CalendarConflictMode: existing?.CalendarConflictMode,
                    ConflictCalendarIds: existing?.ConflictCalendarIds,
                    CalendarReminderMode: resolvedHabitReminderMode,
                    CalendarReminderMinutes: calendarReminderMinutes,
                    SharingMode: sharingMode,
                    RecurrenceInterval: recurrenceInterval,
                    RecurrenceDayOfMonth: recurrenceDayOfMonth,
                    RecurrenceMonthOfYear: recurrenceMonthOfYear,
                    RecurrenceMonthlyPattern: recurrenceMonthlyPattern,
                    RecurrenceMonthlyOrdinal: recurrenceMonthlyOrdinal,
                    RecurrenceMonthlyDayType: recurrenceMonthlyDayType,
                    TargetCalendarId: resolvedTargetCalendarId
                );

                if (habitId.HasValue)
                {
                    return await habitService.UpdateHabitAsync(
                            CurrentUserId,
                            habitId.Value,
                            req,
                            cancellationToken
                        ) ?? throw new NotFoundException($"Habit '{habitId.Value}' was not found.");
                }

                return await habitService.CreateHabitAsync(CurrentUserId, req, cancellationToken);
            }
        );

    [McpServerTool(
        Name = "log_habit",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Log a habit completion, Minimum Viable rep, Planned Skip, or numeric increment for a date."
    )]
    public Task<CallToolResult> LogHabitAsync(
        [Description("Habit ID")] Guid habitId,
        [Description("Status: Full, MinimumViable, PlannedSkip, Slipped, or Missed")]
            HabitLogStatus? status = HabitLogStatus.Full,
        [Description("Optional local date yyyy-MM-dd (defaults to user's today)")]
            string? localDate = null,
        [Description("Optional explicit numeric value")] decimal? loggedValue = null,
        [Description("Optional increment delta for Quantitative/Cap habits")]
            decimal? incrementBy = null,
        [Description("Optional duration in seconds")] int? durationSeconds = null,
        [Description("Optional note")] string? note = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await habitService.RecordLogAsync(
                    CurrentUserId,
                    habitId,
                    new RecordHabitLogRequest(
                        LocalDate: ParseOptionalDate(localDate, nameof(localDate)),
                        Status: status,
                        LoggedValue: loggedValue,
                        IncrementBy: incrementBy,
                        DurationSeconds: durationSeconds,
                        Note: note
                    ),
                    cancellationToken
                )
        );

    [McpServerTool(
        Name = "log_slip",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Record a habit slip or miss with friction reason tags and an optional note.")]
    public Task<CallToolResult> LogSlipAsync(
        [Description("Habit ID")] Guid habitId,
        [Description(
            "Friction reason tags (e.g. TooTired, CalendarConflict, Forgot, LowMotivation, Travel, Sick, Overcommitted)"
        )]
            IReadOnlyList<string>? reasonTags = null,
        [Description("Optional local date yyyy-MM-dd (defaults to user's today)")]
            string? localDate = null,
        [Description("Optional recorded value (for cap-exceeded QuitAvoid habits)")]
            decimal? loggedValue = null,
        [Description("Optional reflection note")] string? note = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await habitService.RecordLogAsync(
                    CurrentUserId,
                    habitId,
                    new RecordHabitLogRequest(
                        LocalDate: ParseOptionalDate(localDate, nameof(localDate)),
                        Status: HabitLogStatus.Slipped,
                        LoggedValue: loggedValue,
                        SlipReasonTags: reasonTags,
                        Note: note
                    ),
                    cancellationToken
                )
        );

    [McpServerTool(
        Name = "manage_vacation_pass",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "List, create, or delete a Vacation / Rest Pass that pauses habits without breaking streaks."
    )]
    public Task<CallToolResult> ManageVacationPassAsync(
        [Description("Action: list, create, or delete")] string action,
        [Description("Title when creating")] string? title = null,
        [Description("Start date yyyy-MM-dd when creating")] string? startDate = null,
        [Description("End date yyyy-MM-dd when creating")] string? endDate = null,
        [Description("Applies to all habits (default true)")] bool appliesToAllHabits = true,
        [Description("Specific habit IDs when appliesToAllHabits is false")]
            IReadOnlyList<Guid>? habitIds = null,
        [Description("Vacation pass ID when deleting")] Guid? passId = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                switch (action.Trim().ToLowerInvariant())
                {
                    case "list":
                        return await habitService.GetVacationPassesAsync(
                            CurrentUserId,
                            cancellationToken
                        );
                    case "create":
                        var start =
                            ParseOptionalDate(startDate, nameof(startDate))
                            ?? throw new DomainValidationException(
                                "startDate is required.",
                                "Missing startDate"
                            );
                        var end =
                            ParseOptionalDate(endDate, nameof(endDate))
                            ?? throw new DomainValidationException(
                                "endDate is required.",
                                "Missing endDate"
                            );
                        return (object)
                            await habitService.CreateVacationPassAsync(
                                CurrentUserId,
                                new UpsertVacationPassRequest(
                                    title ?? "Rest Pass",
                                    start,
                                    end,
                                    appliesToAllHabits,
                                    habitIds
                                ),
                                cancellationToken
                            );
                    case "delete":
                        if (!passId.HasValue)
                        {
                            throw new DomainValidationException(
                                "passId is required when deleting.",
                                "Missing passId"
                            );
                        }
                        var deleted = await habitService.DeleteVacationPassAsync(
                            CurrentUserId,
                            passId.Value,
                            cancellationToken
                        );
                        if (!deleted)
                        {
                            throw new NotFoundException(
                                $"Vacation pass '{passId.Value}' was not found."
                            );
                        }
                        return new { deleted = true, passId = passId.Value };
                    default:
                        throw new DomainValidationException(
                            "Action must be 'list', 'create', or 'delete'.",
                            "Invalid action"
                        );
                }
            }
        );

    [McpServerTool(
        Name = "get_goals",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List the authenticated user's goals, milestones, and linked habit summaries.")]
    public Task<CallToolResult> GetGoalsAsync(
        [Description("Optional status filter: Active, Paused, Completed, Archived")]
            GoalStatus? status = null,
        [Description("Include archived goals (default false)")] bool includeArchived = false,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await goalService.GetGoalsAsync(
                    CurrentUserId,
                    status,
                    null,
                    includeArchived,
                    cancellationToken
                )
        );

    [McpServerTool(
        Name = "create_or_update_goal",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Create a new goal or update an existing goal when goalId is provided.")]
    public Task<CallToolResult> CreateOrUpdateGoalAsync(
        [Description("Goal title (max 200 chars)")] string title,
        [Description("Existing goal ID to update (omit to create new)")] Guid? goalId = null,
        [Description("Optional life area ID")] Guid? lifeAreaId = null,
        [Description("Optional description")] string? description = null,
        [Description("Personal why statement")] string? whyStatement = null,
        [Description("Goal status")] GoalStatus status = GoalStatus.Active,
        [Description("Optional target date yyyy-MM-dd")] string? targetDate = null,
        [Description("Optional numeric target value")] decimal? targetValue = null,
        [Description("Optional target unit")] string? targetUnit = null,
        [Description("Optional current numeric value")] decimal? currentValue = null,
        [Description("Google Calendar reminder mode for this goal: Default, Custom, or None")]
            CalendarReminderMode calendarReminderMode = CalendarReminderMode.Default,
        [Description(
            "Minutes before event start for a Custom Google Calendar popup reminder (0-40320)"
        )]
            int? calendarReminderMinutes = null,
        [Description(
            "Optional secondary writable Google Calendar ID for this goal (pass 'default' to clear back to the dedicated Coach calendar; omit when updating to preserve the existing value)"
        )]
            string? targetCalendarId = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(title))
                {
                    throw new DomainValidationException(
                        "Goal title cannot be empty.",
                        "Invalid title"
                    );
                }

                GoalDto? existing = null;
                if (goalId.HasValue)
                {
                    existing =
                        await goalService.GetGoalByIdAsync(
                            CurrentUserId,
                            goalId.Value,
                            cancellationToken
                        ) ?? throw new NotFoundException($"Goal '{goalId.Value}' was not found.");
                }

                var resolvedGoalReminderMode =
                    calendarReminderMode == CalendarReminderMode.Default
                    && calendarReminderMinutes.HasValue
                        ? CalendarReminderMode.Custom
                        : calendarReminderMode;

                var resolvedTargetCalendarId =
                    targetCalendarId is null ? existing?.TargetCalendarId
                    : string.Equals(
                        targetCalendarId.Trim(),
                        "default",
                        StringComparison.OrdinalIgnoreCase
                    )
                        ? null
                    : targetCalendarId.Trim();

                var req = new UpsertGoalRequest(
                    Title: title.Trim(),
                    LifeAreaId: lifeAreaId,
                    Description: description,
                    WhyStatement: whyStatement,
                    Status: status,
                    TargetDate: ParseOptionalDate(targetDate, nameof(targetDate)),
                    TargetValue: targetValue,
                    TargetUnit: targetUnit,
                    CurrentValue: currentValue,
                    CalendarConflictMode: existing?.CalendarConflictMode
                        ?? GoalCalendarScopeMode.Default,
                    ConflictCalendarIds: existing?.ConflictCalendarIds,
                    CalendarReminderMode: resolvedGoalReminderMode,
                    CalendarReminderMinutes: calendarReminderMinutes,
                    TargetCalendarId: resolvedTargetCalendarId
                );

                if (goalId.HasValue)
                {
                    return await goalService.UpdateGoalAsync(
                            CurrentUserId,
                            goalId.Value,
                            req,
                            cancellationToken
                        ) ?? throw new NotFoundException($"Goal '{goalId.Value}' was not found.");
                }

                return await goalService.CreateGoalAsync(CurrentUserId, req, cancellationToken);
            }
        );

    [McpServerTool(
        Name = "complete_milestone",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Complete or toggle a goal milestone by milestoneId.")]
    public Task<CallToolResult> CompleteMilestoneAsync(
        [Description("Goal milestone ID")] Guid milestoneId,
        [Description("Target completion state (defaults to true)")] bool isCompleted = true,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await goalService.ToggleMilestoneAsync(
                    CurrentUserId,
                    milestoneId,
                    isCompleted,
                    cancellationToken
                ) ?? throw new NotFoundException($"Milestone '{milestoneId}' was not found.")
        );

    [McpServerTool(
        Name = "list_schedule_conflicts",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List scheduled Coach blocks that currently overlap external busy calendar events."
    )]
    public Task<CallToolResult> ListScheduleConflictsAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () => await scheduleService.ListConflictsAsync(CurrentUserId, cancellationToken)
        );

    [McpServerTool(
        Name = "resolve_schedule_conflict",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Resolve a conflicted scheduled block by moving it to the next open slot, switching to Minimum Viable, marking Planned Skip, or ignoring the overlapping event(s) for this block."
    )]
    public Task<CallToolResult> ResolveScheduleConflictAsync(
        [Description("Scheduled block ID")] Guid blockId,
        [Description(
            "Action: MoveToNextOpenSlot, SwitchToMinimumViable, MarkPlannedSkip, or IgnoreConflict"
        )]
            ConflictResolutionAction action,
        [Description("Optional custom start UTC ISO-8601 when using MoveToNextOpenSlot")]
            DateTimeOffset? customStartUtc = null,
        [Description("Optional custom end UTC ISO-8601 when using MoveToNextOpenSlot")]
            DateTimeOffset? customEndUtc = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await scheduleService.ResolveConflictAsync(
                    CurrentUserId,
                    blockId,
                    new ResolveConflictRequest(action, customStartUtc, customEndUtc),
                    cancellationToken
                ) ?? throw new NotFoundException($"Scheduled block '{blockId}' was not found.")
        );

    [McpServerTool(
        Name = "get_schedule",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get the user's Coach schedule, including external read-only Google/ICS calendar events, scheduled Coach blocks, conflicts, and unplaced items."
    )]
    public Task<CallToolResult> GetScheduleAsync(
        [Description("Optional start date yyyy-MM-dd (defaults to user's today)")]
            string? startDate = null,
        [Description("Number of days to retrieve (1-7, default 1)")] int days = 1,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await scheduleService.GetScheduleAsync(
                    CurrentUserId,
                    ParseOptionalDate(startDate, nameof(startDate)),
                    days,
                    cancellationToken
                )
        );

    [McpServerTool(
        Name = "propose_daily_schedule",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Generate a draft Propose & Confirm daily or multi-day schedule fitting habits, routines, and due milestones into free slots."
    )]
    public Task<CallToolResult> ProposeDailyScheduleAsync(
        [Description("Optional start date yyyy-MM-dd (defaults to user's today)")]
            string? startDate = null,
        [Description("Number of days to plan (1-7, default 1)")] int days = 1,
        [Description("Replace existing unconfirmed draft proposals in the window (default true)")]
            bool replaceExistingProposals = true,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await scheduleService.ProposeScheduleAsync(
                    CurrentUserId,
                    new ProposeScheduleRequest(
                        ParseOptionalDate(startDate, nameof(startDate)),
                        days,
                        replaceExistingProposals,
                        IncludeMilestones: true
                    ),
                    cancellationToken
                )
        );

    [McpServerTool(
        Name = "confirm_schedule_blocks",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Confirm proposed schedule blocks (optionally syncing them to the dedicated Coach Google Calendar)."
    )]
    public Task<CallToolResult> ConfirmScheduleBlocksAsync(
        [Description(
            "Optional list of specific scheduled block IDs to confirm (omit/null to confirm all Proposed blocks)"
        )]
            IReadOnlyList<Guid>? blockIds = null,
        [Description("Whether to sync confirmed blocks to Google Calendar (default true)")]
            bool syncToGoogleCalendar = true,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await scheduleService.ConfirmBlocksAsync(
                    CurrentUserId,
                    new ConfirmScheduleBlocksRequest(blockIds, syncToGoogleCalendar),
                    cancellationToken
                )
        );

    [McpServerTool(
        Name = "generate_weekly_brief",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Generate or queue a new Weekly Coaching Brief summarizing the past 7 days of consistency, friction tags, and 1-click proposals."
    )]
    public Task<CallToolResult> GenerateWeeklyBriefAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await coachAiService.EnqueueWeeklyBriefAsync(CurrentUserId, cancellationToken)
        );

    [McpServerTool(
        Name = "get_weekly_brief",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Get the user's most recent Weekly Coaching Brief and attached proposals.")]
    public Task<CallToolResult> GetWeeklyBriefAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                (object?)
                    await coachAiService.GetLatestWeeklyBriefAsync(CurrentUserId, cancellationToken)
                ?? new { message = "No weekly coaching brief has been generated yet." }
        );

    [McpServerTool(
        Name = "list_coach_proposals",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List Coach proposals (optionally filtered by Pending, Accepted, or Dismissed status)."
    )]
    public Task<CallToolResult> ListCoachProposalsAsync(
        [Description("Optional status filter: Pending, Accepted, or Dismissed")]
            CoachProposalStatus? status = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await coachAiService.ListProposalsAsync(CurrentUserId, status, cancellationToken)
        );

    [McpServerTool(
        Name = "respond_to_coach_proposal",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Accept (apply) or dismiss a pending CoachProposal by proposalId.")]
    public Task<CallToolResult> RespondToCoachProposalAsync(
        [Description("Proposal ID")] Guid proposalId,
        [Description("True to accept and apply the change, false to dismiss")] bool accept,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await coachAiService.RespondToProposalAsync(
                    CurrentUserId,
                    proposalId,
                    accept,
                    cancellationToken
                ) ?? throw new NotFoundException($"Proposal '{proposalId}' was not found.")
        );

    [McpServerTool(
        Name = "get_habit_analytics",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get habit adherence overview, consistency heatmap, Habit Strength trends, slip friction breakdown, and goal timelines."
    )]
    public Task<CallToolResult> GetHabitAnalyticsAsync(
        [Description("Window length in days (7-365, default 90)")] int days = 90,
        [Description("Optional habit ID filter")] Guid? habitId = null,
        [Description("Optional goal ID filter")] Guid? goalId = null,
        [Description("Optional calendar year for the 1-year heatmap (omit for rolling window)")]
            int? heatmapYear = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    ) =>
        McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await analyticsService.GetOverviewAsync(
                    CurrentUserId,
                    days,
                    habitId,
                    goalId,
                    heatmapYear,
                    cancellationToken
                )
        );

    private static DateOnly? ParseOptionalDate(string? raw, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!DateOnly.TryParse(raw.Trim(), out var parsed))
        {
            throw new DomainValidationException(
                $"{fieldName} must be formatted as yyyy-MM-dd.",
                "Invalid date"
            );
        }

        return parsed;
    }
}
