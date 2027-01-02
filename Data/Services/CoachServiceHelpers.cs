using System.Globalization;
using System.Text.Json;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Core.Scheduling;
using App.Data.Entities;

namespace App.Data.Services;

internal static class CoachServiceHelpers
{
    internal static string ValidateTimeZone(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            throw new DomainValidationException("Time zone ID is required.", "Invalid time zone");
        }

        var trimmed = timeZoneId.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _))
        {
            throw new DomainValidationException(
                $"Time zone '{trimmed}' is not recognized.",
                "Invalid time zone"
            );
        }

        return trimmed;
    }

    internal static TimeOnly ParseRequiredTime(string value, string fieldName)
    {
        if (
            string.IsNullOrWhiteSpace(value)
            || !TimeOnly.TryParseExact(
                value.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed
            )
        )
        {
            throw new DomainValidationException(
                $"{fieldName} must use 24-hour HH:mm format (e.g. 07:30).",
                "Invalid time format"
            );
        }

        return parsed;
    }

    internal static string? NormalizeOptionalTime(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parsed = ParseRequiredTime(value, fieldName);
        return parsed.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    internal static IReadOnlyList<HabitPreferredWindowDto> NormalizePreferredWindows(
        IReadOnlyList<HabitPreferredWindowDto>? windows,
        string? legacyStart,
        string? legacyEnd
    )
    {
        if (windows is not null)
        {
            if (windows.Count > 6)
            {
                throw new DomainValidationException(
                    "At most 6 preferred time windows can be configured per habit.",
                    "Too many preferred windows"
                );
            }

            var normalized = new List<HabitPreferredWindowDto>(windows.Count);
            var seen = new HashSet<(string Start, string? End)>();

            for (var i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                var startParsed = ParseRequiredTime(
                    w.StartLocal,
                    $"PreferredWindows[{i}].StartLocal"
                );
                var startNorm = startParsed.ToString("HH:mm", CultureInfo.InvariantCulture);
                var endNorm = NormalizeOptionalTime(w.EndLocal, $"PreferredWindows[{i}].EndLocal");
                if (endNorm is not null)
                {
                    var endParsed = ParseRequiredTime(endNorm, $"PreferredWindows[{i}].EndLocal");
                    if (endParsed <= startParsed)
                    {
                        throw new DomainValidationException(
                            "Preferred window end time must be after start time.",
                            "Invalid preferred window"
                        );
                    }
                }

                if (seen.Add((startNorm, endNorm)))
                {
                    normalized.Add(new HabitPreferredWindowDto(startNorm, endNorm));
                }
            }

            return normalized;
        }

        var normStart = NormalizeOptionalTime(legacyStart, "PreferredWindowStartLocal");
        var normEnd = NormalizeOptionalTime(legacyEnd, "PreferredWindowEndLocal");
        if (normStart is null)
        {
            if (normEnd is not null)
            {
                throw new DomainValidationException(
                    "Preferred window start time is required when an end time is specified.",
                    "Invalid preferred window"
                );
            }

            return [];
        }

        if (normEnd is not null)
        {
            var s = ParseRequiredTime(normStart, "PreferredWindowStartLocal");
            var e = ParseRequiredTime(normEnd, "PreferredWindowEndLocal");
            if (e <= s)
            {
                throw new DomainValidationException(
                    "Preferred window end time must be after start time.",
                    "Invalid preferred window"
                );
            }
        }

        return [new HabitPreferredWindowDto(normStart, normEnd)];
    }

    internal static string? SerializePreferredWindows(
        IReadOnlyList<HabitPreferredWindowDto> windows
    ) => windows.Count == 0 ? null : JsonSerializer.Serialize(windows);

    internal static IReadOnlyList<HabitPreferredWindowDto> ResolvePreferredWindows(Habit habit)
    {
        if (!string.IsNullOrWhiteSpace(habit.PreferredWindowsJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<HabitPreferredWindowDto>>(
                    habit.PreferredWindowsJson
                );
                if (parsed is { Count: > 0 })
                {
                    return parsed.Where(w => !string.IsNullOrWhiteSpace(w.StartLocal)).ToList();
                }
            }
            catch (JsonException)
            {
                // Fall through to legacy scalar columns.
            }
        }

        if (!string.IsNullOrWhiteSpace(habit.PreferredWindowStartLocal))
        {
            return
            [
                new HabitPreferredWindowDto(
                    habit.PreferredWindowStartLocal,
                    habit.PreferredWindowEndLocal
                ),
            ];
        }

        return [];
    }

    internal static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (
            !string.IsNullOrWhiteSpace(timeZoneId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId.Trim(), out var tz)
        )
        {
            return tz;
        }

        return TimeZoneInfo.Utc;
    }

    internal static DateOnly ResolveUserLocalDate(string timeZoneId, DateTimeOffset? utcNow = null)
    {
        var now = utcNow ?? DateTimeOffset.UtcNow;
        var tz = ResolveTimeZone(timeZoneId);
        var local = TimeZoneInfo.ConvertTime(now, tz);
        return DateOnly.FromDateTime(local.DateTime);
    }

    internal static IReadOnlyList<string> DeserializeTags(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static string? SerializeTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return null;
        }

        var cleaned = tags.Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned);
    }

    internal static IReadOnlyList<HabitLog> SelectLogsForHabit(
        Habit habit,
        Guid viewingUserId,
        ShareAccessRole accessRole,
        IReadOnlyList<HabitLog> allHabitLogs
    )
    {
        if (habit.SharingMode == HabitSharingMode.SharedCompletion)
        {
            return allHabitLogs
                .GroupBy(l => l.LocalDate)
                .Select(g =>
                    g.OrderByDescending(l => l.UserId == habit.UserId)
                        .ThenByDescending(l => l.ModifiedAt)
                        .First()
                )
                .ToList();
        }

        var targetUserId = accessRole == ShareAccessRole.Viewer ? habit.UserId : viewingUserId;
        return allHabitLogs.Where(l => l.UserId == targetUserId).ToList();
    }

    internal static HabitLogDto MapLogDto(HabitLog log) =>
        new(
            log.Id,
            log.HabitId,
            log.LocalDate,
            log.Status,
            log.LoggedValue,
            log.DurationSeconds,
            DeserializeTags(log.SlipReasonTagsJson),
            log.Note,
            log.CompletedAtUtc,
            log.ClientMutationId,
            log.ModifiedAt,
            log.LoggedByUserId ?? log.UserId,
            log.LoggedByUser?.Username ?? log.User?.Username
        );

    internal static HabitAdherenceSnapshotDto EvaluateHabitSnapshot(
        Habit habit,
        IReadOnlyList<HabitLog> logs,
        IReadOnlyList<VacationPass> passes,
        DateOnly referenceDate
    )
    {
        var spec = ToScheduleSpec(habit);
        var points = logs.Select(l => new HabitLogPoint(l.LocalDate, l.Status, l.LoggedValue))
            .ToList();
        var vacations = passes
            .Where(p => p.AppliesToAllHabits || p.Habits.Any(vh => vh.HabitId == habit.Id))
            .Select(p => new VacationWindow(p.StartDate, p.EndDate))
            .ToList();

        var todayLogEntity = logs.FirstOrDefault(l => l.LocalDate == referenceDate);
        var todayLogDto = todayLogEntity is null ? null : MapLogDto(todayLogEntity);

        return AdherenceCalculator.EvaluateHabit(
            spec,
            points,
            vacations,
            referenceDate,
            todayLogDto
        );
    }

    internal static HabitScheduleSpec ToScheduleSpec(Habit h) =>
        new(
            h.Id,
            h.Kind,
            h.CadenceType,
            h.WeekdaysMask,
            h.TimesPerWeekTarget,
            h.EveryNDaysInterval,
            h.StartDate,
            h.TargetValue,
            h.MaxAllowedValue,
            h.AutoCleanMode,
            h.RecurrenceInterval,
            h.RecurrenceDayOfMonth,
            h.RecurrenceMonthOfYear,
            h.RecurrenceMonthlyPattern,
            h.RecurrenceMonthlyOrdinal,
            h.RecurrenceMonthlyDayType
        );

    internal static HabitDto MapHabitDto(
        Habit habit,
        IReadOnlyList<HabitLog> logs,
        IReadOnlyList<VacationPass> passes,
        DateOnly referenceDate,
        ShareAccessRole accessRole = ShareAccessRole.Owner,
        string? ownerUsername = null,
        IReadOnlyList<SharedMemberDto>? sharedMembers = null,
        IReadOnlyList<HabitParticipantStatusDto>? participantStatuses = null,
        bool hideGoalLink = false,
        string? targetCalendarId = null,
        string? targetCalendarName = null
    )
    {
        var adherence = EvaluateHabitSnapshot(habit, logs, passes, referenceDate);
        var preferredWindows = ResolvePreferredWindows(habit);
        var isOwner = accessRole == ShareAccessRole.Owner;
        var acceptedCount =
            sharedMembers?.Count(m => m.Status == ShareStatus.Accepted)
            ?? habit.Shares.Count(s => s.Status == ShareStatus.Accepted);
        var isShared = acceptedCount > 0 || !isOwner;
        return new HabitDto(
            habit.Id,
            hideGoalLink ? null : habit.GoalId,
            hideGoalLink ? null : habit.Goal?.Title,
            isOwner ? habit.LifeAreaId : null,
            isOwner ? habit.LifeArea?.Name : null,
            isOwner ? habit.LifeArea?.IconName : null,
            isOwner ? habit.LifeArea?.ColorToken : null,
            isOwner ? habit.RoutineStackId : null,
            isOwner ? habit.RoutineStack?.Name : null,
            isOwner ? habit.RoutineOrder : null,
            habit.Title,
            habit.Description,
            habit.Kind,
            habit.CadenceType,
            habit.WeekdaysMask,
            habit.TimesPerWeekTarget,
            habit.EveryNDaysInterval,
            habit.StartDate,
            habit.TargetValue,
            habit.TargetUnit,
            habit.MinimumViableTitle,
            habit.MinimumViableTarget,
            habit.MaxAllowedValue,
            habit.AutoCleanMode,
            habit.CueText,
            isOwner ? habit.StackedAfterHabitId : null,
            isOwner ? habit.StackedAfterHabit?.Title : null,
            habit.IfThenPlan,
            habit.WhyStatement,
            isOwner
                ? (preferredWindows.FirstOrDefault()?.StartLocal ?? habit.PreferredWindowStartLocal)
                : null,
            isOwner
                ? (preferredWindows.FirstOrDefault()?.EndLocal ?? habit.PreferredWindowEndLocal)
                : null,
            isOwner ? preferredWindows : [],
            habit.EstimatedMinutes,
            habit.BufferMinutes,
            isOwner && habit.AutoScheduleEnabled,
            habit.RampEnabled,
            habit.RampStepDelta,
            habit.RampIntervalWeeks,
            habit.RampMaxTarget,
            isOwner && habit.IsMutedForPush,
            isOwner && habit.IsArchived,
            adherence,
            habit.CreatedAt,
            habit.ModifiedAt,
            isOwner ? habit.CalendarConflictMode : null,
            isOwner ? DeserializeConflictCalendarIds(habit.ConflictCalendarIdsJson) : [],
            isOwner ? habit.CalendarReminderMode : null,
            isOwner ? habit.CalendarReminderMinutes : null,
            habit.SharingMode,
            accessRole,
            ownerUsername ?? habit.User?.Username,
            isShared,
            acceptedCount,
            sharedMembers,
            participantStatuses,
            habit.RecurrenceInterval,
            habit.RecurrenceDayOfMonth,
            habit.RecurrenceMonthOfYear,
            habit.RecurrenceMonthlyPattern,
            habit.RecurrenceMonthlyOrdinal,
            habit.RecurrenceMonthlyDayType,
            targetCalendarId,
            targetCalendarName
        );
    }

    internal static string? SerializeConflictCalendarIds(
        GoalCalendarScopeMode? mode,
        IReadOnlyList<string>? ids
    )
    {
        if (mode is null or GoalCalendarScopeMode.Default || ids is null || ids.Count == 0)
        {
            return null;
        }

        var cleaned = ids.Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(50)
            .ToList();

        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned);
    }

    internal static int? NormalizeCalendarReminderMinutes(CalendarReminderMode? mode, int? minutes)
    {
        if (mode != CalendarReminderMode.Custom)
        {
            return null;
        }

        if (
            !minutes.HasValue
            || minutes.Value < CalendarReminderResolver.MinReminderMinutes
            || minutes.Value > CalendarReminderResolver.MaxReminderMinutes
        )
        {
            throw new DomainValidationException(
                $"Calendar reminder minutes must be between {CalendarReminderResolver.MinReminderMinutes} and {CalendarReminderResolver.MaxReminderMinutes} when using a custom reminder.",
                "Invalid calendar reminder"
            );
        }

        return minutes.Value;
    }

    internal static bool IsBlockPausedByVacation(
        Guid? habitId,
        Guid? routineStackId,
        DateOnly blockDate,
        IReadOnlyList<VacationPass> passes,
        IReadOnlyDictionary<Guid, List<Habit>> routineHabitsById
    )
    {
        if (passes.Count == 0)
        {
            return false;
        }

        var activePasses = passes
            .Where(v => blockDate >= v.StartDate && blockDate <= v.EndDate)
            .ToList();
        if (activePasses.Count == 0)
        {
            return false;
        }

        if (habitId.HasValue)
        {
            return activePasses.Any(v =>
                v.AppliesToAllHabits || v.Habits.Any(vh => vh.HabitId == habitId.Value)
            );
        }

        if (routineStackId.HasValue)
        {
            if (activePasses.Any(v => v.AppliesToAllHabits))
            {
                return true;
            }

            if (
                !routineHabitsById.TryGetValue(routineStackId.Value, out var members)
                || members.Count == 0
            )
            {
                return false;
            }

            var nonUnscheduled = members
                .Where(h => h.CadenceType != HabitCadenceType.Unscheduled)
                .ToList();
            if (nonUnscheduled.Count == 0)
            {
                return false;
            }

            var dueMembers = nonUnscheduled
                .Where(h => AdherenceCalculator.IsScheduledOnDate(ToScheduleSpec(h), blockDate))
                .ToList();
            var targetMembers = dueMembers.Count > 0 ? dueMembers : nonUnscheduled;

            return targetMembers.All(m =>
                activePasses.Any(v => v.Habits.Any(vh => vh.HabitId == m.Id))
            );
        }

        return false;
    }

    internal static IReadOnlyList<string> DeserializeConflictCalendarIds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
