using System.Collections.Concurrent;
using System.Globalization;
using App.Core.Coach;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class CoachPreferencesService(
    AppDbContext dbContext,
    IClientTimeZoneAccessor? clientTimeZoneAccessor = null
) : ICoachPreferencesService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> EnsureLocks = new();

    public async Task<UserCoachPreferencesDto> GetAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await EnsureCreatedAsync(userId, cancellationToken);
        return MapDto(prefs);
    }

    public async Task<UserCoachPreferencesDto> UpdateAsync(
        Guid userId,
        UpdateCoachPreferencesRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var tz = CoachServiceHelpers.ValidateTimeZone(request.TimeZoneId);
        var activeStart = CoachServiceHelpers.ParseRequiredTime(
            request.ActiveDayStartLocal,
            nameof(request.ActiveDayStartLocal)
        );
        var activeEnd = CoachServiceHelpers.ParseRequiredTime(
            request.ActiveDayEndLocal,
            nameof(request.ActiveDayEndLocal)
        );
        if (activeEnd <= activeStart)
        {
            throw new DomainValidationException(
                "Active day end time must be after active day start time.",
                "Invalid active day window"
            );
        }

        var quietStart = CoachServiceHelpers.NormalizeOptionalTime(
            request.QuietHoursStartLocal,
            nameof(request.QuietHoursStartLocal)
        );
        var quietEnd = CoachServiceHelpers.NormalizeOptionalTime(
            request.QuietHoursEndLocal,
            nameof(request.QuietHoursEndLocal)
        );
        if ((quietStart is null) != (quietEnd is null))
        {
            throw new DomainValidationException(
                "Quiet hours start and end times must both be set or both cleared.",
                "Invalid quiet hours"
            );
        }

        var autoProposeTime = CoachServiceHelpers.ParseRequiredTime(
            request.AutoProposeTimeLocal,
            nameof(request.AutoProposeTimeLocal)
        );
        var morningMotivationTime = CoachServiceHelpers.ParseRequiredTime(
            request.MorningMotivationTimeLocal,
            nameof(request.MorningMotivationTimeLocal)
        );

        var prefs = await EnsureCreatedAsync(userId, cancellationToken);
        var wasAutoProposeEnabled = prefs.AutoProposeScheduleEnabled;
        var previousHorizonDays = prefs.AutoProposeHorizonDays;

        prefs.TimeZoneId = tz;
        prefs.ActiveDayStartLocal = activeStart.ToString("HH:mm", CultureInfo.InvariantCulture);
        prefs.ActiveDayEndLocal = activeEnd.ToString("HH:mm", CultureInfo.InvariantCulture);
        prefs.QuietHoursStartLocal = quietStart;
        prefs.QuietHoursEndLocal = quietEnd;
        prefs.EnergyPeakWindow = request.EnergyPeakWindow;
        prefs.AiEnabled = request.AiEnabled;
        prefs.PersonaPreset = request.PersonaPreset;
        prefs.PersonalContextNote = string.IsNullOrWhiteSpace(request.PersonalContextNote)
            ? null
            : request.PersonalContextNote.Trim();
        prefs.EnableAtRiskNudgePush = request.EnableAtRiskNudgePush;
        prefs.EnableCalendarConflictPush = request.EnableCalendarConflictPush;
        prefs.EnableWeeklyBriefPush = request.EnableWeeklyBriefPush;
        prefs.DefaultBufferMinutes = request.DefaultBufferMinutes;
        prefs.AutoProposeScheduleEnabled = request.AutoProposeScheduleEnabled;
        prefs.AutoProposeHorizonDays = Math.Clamp(request.AutoProposeHorizonDays, 1, 7);
        prefs.AutoProposeTimeLocal = autoProposeTime.ToString(
            "HH:mm",
            CultureInfo.InvariantCulture
        );
        prefs.EnableAutoProposePush = request.EnableAutoProposePush;
        prefs.EnableOverdueBlockReminders = request.EnableOverdueBlockReminders;
        prefs.OverdueBlockGraceMinutes = Math.Clamp(request.OverdueBlockGraceMinutes, 5, 240);
        prefs.AutoWeeklyBriefEnabled = request.AutoWeeklyBriefEnabled;
        prefs.EnableMorningMotivationPush = request.EnableMorningMotivationPush;
        prefs.MorningMotivationTimeLocal = morningMotivationTime.ToString(
            "HH:mm",
            CultureInfo.InvariantCulture
        );
        prefs.HasCompletedOnboarding = request.HasCompletedOnboarding;

        if (
            (!wasAutoProposeEnabled && prefs.AutoProposeScheduleEnabled)
            || (
                prefs.AutoProposeScheduleEnabled
                && prefs.AutoProposeHorizonDays > previousHorizonDays
            )
        )
        {
            prefs.LastAutoProposedLocalDate = null;
        }

        var notifPrefs = await dbContext.UserNotificationPreferences.FirstOrDefaultAsync(
            n => n.UserId == userId,
            cancellationToken
        );
        if (notifPrefs is not null)
        {
            notifPrefs.TimeZoneId = tz;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapDto(prefs);
    }

    public async Task<DateOnly> GetUserLocalDateAsync(
        Guid userId,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default
    )
    {
        var tz = await dbContext
            .UserCoachPreferences.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => p.TimeZoneId)
            .FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(tz))
        {
            var clientTz = clientTimeZoneAccessor?.GetClientTimeZoneId();
            if (IsRecognizedNonUtc(clientTz))
            {
                tz = clientTz!.Trim();
            }
        }

        return CoachServiceHelpers.ResolveUserLocalDate(tz ?? "UTC", utcNow);
    }

    private async Task<UserCoachPreferences> EnsureCreatedAsync(
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        var existingFast = await dbContext.UserCoachPreferences.FirstOrDefaultAsync(
            p => p.UserId == userId,
            cancellationToken
        );
        if (existingFast is not null)
        {
            return existingFast;
        }

        var userLock = EnsureLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await userLock.WaitAsync(cancellationToken);
        try
        {
            var existing = await dbContext.UserCoachPreferences.FirstOrDefaultAsync(
                p => p.UserId == userId,
                cancellationToken
            );
            if (existing is not null)
            {
                return existing;
            }

            var userExists = await dbContext
                .Users.AsNoTracking()
                .AnyAsync(u => u.Id == userId, cancellationToken);
            if (!userExists)
            {
                throw new NotFoundException($"User '{userId}' was not found.");
            }

            var notifTz = await dbContext
                .UserNotificationPreferences.AsNoTracking()
                .Where(n => n.UserId == userId)
                .Select(n => n.TimeZoneId)
                .FirstOrDefaultAsync(cancellationToken);

            var clientTz = clientTimeZoneAccessor?.GetClientTimeZoneId();
            var initialTimeZone = ResolveInitialTimeZone(notifTz, clientTz);

            var created = new UserCoachPreferences
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TimeZoneId = initialTimeZone,
            };
            dbContext.UserCoachPreferences.Add(created);
            await dbContext.SaveChangesAsync(cancellationToken);
            return created;
        }
        finally
        {
            userLock.Release();
        }
    }

    private static string ResolveInitialTimeZone(string? notifTz, string? clientTz)
    {
        if (IsRecognizedNonUtc(notifTz))
        {
            return notifTz!.Trim();
        }

        if (IsRecognizedNonUtc(clientTz))
        {
            return clientTz!.Trim();
        }

        if (
            !string.IsNullOrWhiteSpace(notifTz)
            && TimeZoneInfo.TryFindSystemTimeZoneById(notifTz.Trim(), out _)
        )
        {
            return notifTz.Trim();
        }

        return "UTC";
    }

    private static bool IsRecognizedNonUtc(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return false;
        }

        var trimmed = timeZoneId.Trim();
        return !string.Equals(trimmed, "UTC", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(trimmed, "Etc/UTC", StringComparison.OrdinalIgnoreCase)
            && TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _);
    }

    private static UserCoachPreferencesDto MapDto(UserCoachPreferences p) =>
        new(
            p.TimeZoneId,
            p.ActiveDayStartLocal,
            p.ActiveDayEndLocal,
            p.QuietHoursStartLocal,
            p.QuietHoursEndLocal,
            p.EnergyPeakWindow,
            p.AiEnabled,
            p.PersonaPreset,
            p.PersonalContextNote,
            p.EnableAtRiskNudgePush,
            p.EnableCalendarConflictPush,
            p.EnableWeeklyBriefPush,
            p.DefaultBufferMinutes,
            p.ModifiedAt,
            p.AutoProposeScheduleEnabled,
            p.AutoProposeHorizonDays,
            p.AutoProposeTimeLocal,
            p.EnableAutoProposePush,
            p.LastAutoProposedLocalDate,
            p.LastAutoProposedAtUtc,
            p.EnableOverdueBlockReminders,
            p.OverdueBlockGraceMinutes,
            p.AutoWeeklyBriefEnabled,
            p.LastAutoWeeklyBriefLocalDate,
            p.HasCompletedOnboarding,
            p.EnableMorningMotivationPush,
            p.MorningMotivationTimeLocal,
            p.LastMorningMotivationLocalDate
        );
}
