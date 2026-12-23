using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using App.Core.Coach;

namespace App.Core.Scheduling;

public sealed record ParsedIcsEvent(
    string ExternalEventId,
    string Summary,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    bool IsAllDay,
    ExternalEventBusyState BusyState
);

/// <summary>
/// Pure RFC 5545 calendar parser with bounded DAILY and WEEKLY RRULE expansion.
/// </summary>
public static partial class IcsFeedParser
{
    private const int MaxExpandedOccurrencesPerEvent = 400;

    public static IReadOnlyList<ParsedIcsEvent> ParseEvents(
        string icsContent,
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        TimeZoneInfo? defaultTimeZone = null
    )
    {
        if (string.IsNullOrWhiteSpace(icsContent))
        {
            return [];
        }

        defaultTimeZone ??= TimeZoneInfo.Utc;
        var unfolded = UnfoldLines(icsContent);
        var results = new List<ParsedIcsEvent>();

        var inEvent = false;
        Dictionary<string, List<(string Params, string Value)>>? currentProps = null;

        foreach (var rawLine in unfolded)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (string.Equals(line, "BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inEvent = true;
                currentProps = new Dictionary<string, List<(string, string)>>(
                    StringComparer.OrdinalIgnoreCase
                );
                continue;
            }

            if (string.Equals(line, "END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (inEvent && currentProps is not null)
                {
                    AddEventOrOccurrences(
                        currentProps,
                        rangeStartUtc,
                        rangeEndUtc,
                        defaultTimeZone,
                        results
                    );
                }

                inEvent = false;
                currentProps = null;
                continue;
            }

            if (!inEvent || currentProps is null)
            {
                continue;
            }

            var colonIndex = FindPropertySeparator(line);
            if (colonIndex <= 0)
            {
                continue;
            }

            var left = line[..colonIndex];
            var value = line[(colonIndex + 1)..];
            var semiIndex = left.IndexOf(';');
            var propName = semiIndex >= 0 ? left[..semiIndex].Trim() : left.Trim();
            var paramPart = semiIndex >= 0 ? left[(semiIndex + 1)..] : string.Empty;

            if (!currentProps.TryGetValue(propName, out var list))
            {
                list = [];
                currentProps[propName] = list;
            }
            list.Add((paramPart, value));
        }

        return results;
    }

    private static List<string> UnfoldLines(string content)
    {
        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var rawLines = normalized.Split('\n');
        var unfolded = new List<string>(rawLines.Length);

        foreach (var line in rawLines)
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t') && unfolded.Count > 0)
            {
                unfolded[^1] += line[1..];
            }
            else
            {
                unfolded.Add(line);
            }
        }

        return unfolded;
    }

    private static int FindPropertySeparator(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (line[i] == ':' && !inQuotes)
            {
                return i;
            }
        }

        return -1;
    }

    private static void AddEventOrOccurrences(
        Dictionary<string, List<(string Params, string Value)>> props,
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        TimeZoneInfo defaultTimeZone,
        List<ParsedIcsEvent> results
    )
    {
        var status = GetFirstValue(props, "STATUS")?.Trim();
        if (string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!props.TryGetValue("DTSTART", out var startEntries) || startEntries.Count == 0)
        {
            return;
        }

        var (startParams, startRaw) = startEntries[0];
        if (
            !TryParseIcsDateTime(
                startParams,
                startRaw,
                defaultTimeZone,
                out var startUtc,
                out var isAllDay,
                out var eventTz
            )
        )
        {
            return;
        }

        DateTimeOffset endUtc;
        if (props.TryGetValue("DTEND", out var endEntries) && endEntries.Count > 0)
        {
            if (
                !TryParseIcsDateTime(
                    endEntries[0].Params,
                    endEntries[0].Value,
                    eventTz,
                    out endUtc,
                    out _,
                    out _
                )
            )
            {
                endUtc = isAllDay ? startUtc.AddDays(1) : startUtc.AddHours(1);
            }
        }
        else if (TryParseDuration(GetFirstValue(props, "DURATION"), out var dur))
        {
            endUtc = startUtc.Add(dur);
        }
        else
        {
            endUtc = isAllDay ? startUtc.AddDays(1) : startUtc.AddHours(1);
        }

        if (endUtc <= startUtc)
        {
            endUtc = isAllDay ? startUtc.AddDays(1) : startUtc.AddMinutes(30);
        }

        var duration = endUtc - startUtc;
        var summary = UnescapeIcsText(GetFirstValue(props, "SUMMARY") ?? "Busy");
        var uid = (GetFirstValue(props, "UID") ?? Guid.NewGuid().ToString("N")).Trim();

        var transp = GetFirstValue(props, "TRANSP")?.Trim();
        var busyState =
            string.Equals(transp, "TRANSPARENT", StringComparison.OrdinalIgnoreCase)
                ? ExternalEventBusyState.Free
            : string.Equals(status, "TENTATIVE", StringComparison.OrdinalIgnoreCase)
                ? ExternalEventBusyState.Tentative
            : ExternalEventBusyState.Busy;

        var rrule = GetFirstValue(props, "RRULE");
        if (string.IsNullOrWhiteSpace(rrule))
        {
            if (endUtc > rangeStartUtc && startUtc < rangeEndUtc)
            {
                results.Add(
                    new ParsedIcsEvent(uid, summary, startUtc, endUtc, isAllDay, busyState)
                );
            }
            return;
        }

        ExpandRrule(
            uid,
            summary,
            startUtc,
            duration,
            isAllDay,
            busyState,
            rrule,
            eventTz,
            rangeStartUtc,
            rangeEndUtc,
            results
        );
    }

    private static void ExpandRrule(
        string uid,
        string summary,
        DateTimeOffset dtStartUtc,
        TimeSpan duration,
        bool isAllDay,
        ExternalEventBusyState busyState,
        string rrule,
        TimeZoneInfo eventTz,
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        List<ParsedIcsEvent> results
    )
    {
        var parts = rrule
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(kv => kv.Length == 2)
            .ToDictionary(
                kv => kv[0].Trim().ToUpperInvariant(),
                kv => kv[1].Trim(),
                StringComparer.OrdinalIgnoreCase
            );

        if (!parts.TryGetValue("FREQ", out var freq))
        {
            if (dtStartUtc + duration > rangeStartUtc && dtStartUtc < rangeEndUtc)
            {
                results.Add(
                    new ParsedIcsEvent(
                        uid,
                        summary,
                        dtStartUtc,
                        dtStartUtc + duration,
                        isAllDay,
                        busyState
                    )
                );
            }
            return;
        }

        var interval =
            parts.TryGetValue("INTERVAL", out var intRaw)
            && int.TryParse(intRaw, out var iv)
            && iv > 0
                ? iv
                : 1;
        int? maxCount =
            parts.TryGetValue("COUNT", out var cntRaw) && int.TryParse(cntRaw, out var c) && c > 0
                ? c
                : null;
        DateTimeOffset? untilUtc = null;
        if (
            parts.TryGetValue("UNTIL", out var untilRaw)
            && TryParseIcsDateTime(
                string.Empty,
                untilRaw,
                eventTz,
                out var parsedUntil,
                out _,
                out _
            )
        )
        {
            untilUtc = parsedUntil;
        }

        var startLocal = TimeZoneInfo.ConvertTime(dtStartUtc, eventTz);
        var byDays = ParseByDays(parts.GetValueOrDefault("BYDAY"));
        var effectiveEnd =
            untilUtc.HasValue && untilUtc.Value < rangeEndUtc ? untilUtc.Value : rangeEndUtc;

        if (string.Equals(freq, "DAILY", StringComparison.OrdinalIgnoreCase))
        {
            var count = 0;
            var dayStep = 0;
            while (count < (maxCount ?? MaxExpandedOccurrencesPerEvent) && dayStep < 2000)
            {
                var occLocal = startLocal.Date.AddDays(dayStep) + startLocal.TimeOfDay;
                var occUtc = new DateTimeOffset(
                    occLocal,
                    eventTz.GetUtcOffset(occLocal)
                ).ToUniversalTime();
                if (occUtc > effectiveEnd)
                {
                    break;
                }

                count++;
                if (occUtc + duration > rangeStartUtc && occUtc < rangeEndUtc)
                {
                    results.Add(
                        new ParsedIcsEvent(
                            $"{uid}#{occUtc:yyyyMMddTHHmmssZ}",
                            summary,
                            occUtc,
                            occUtc + duration,
                            isAllDay,
                            busyState
                        )
                    );
                }

                dayStep += interval;
            }
            return;
        }

        if (string.Equals(freq, "WEEKLY", StringComparison.OrdinalIgnoreCase))
        {
            var days = byDays.Count > 0 ? byDays : [startLocal.DayOfWeek];
            var startMonday = AdherenceCalculator.GetMondayOfWeek(
                DateOnly.FromDateTime(startLocal.Date)
            );
            var count = 0;
            for (var week = 0; week < 300; week += interval)
            {
                var weekStart = startMonday.AddDays(week * 7);
                for (var d = 0; d < 7; d++)
                {
                    var candidateDate = weekStart.AddDays(d);
                    if (!days.Contains(candidateDate.DayOfWeek))
                    {
                        continue;
                    }

                    var occLocal = candidateDate.ToDateTime(
                        TimeOnly.FromTimeSpan(startLocal.TimeOfDay)
                    );
                    var occUtc = new DateTimeOffset(
                        occLocal,
                        eventTz.GetUtcOffset(occLocal)
                    ).ToUniversalTime();
                    if (occUtc < dtStartUtc)
                    {
                        continue;
                    }
                    if (occUtc > effectiveEnd)
                    {
                        return;
                    }

                    count++;
                    if (occUtc + duration > rangeStartUtc && occUtc < rangeEndUtc)
                    {
                        results.Add(
                            new ParsedIcsEvent(
                                $"{uid}#{occUtc:yyyyMMddTHHmmssZ}",
                                summary,
                                occUtc,
                                occUtc + duration,
                                isAllDay,
                                busyState
                            )
                        );
                    }

                    if (count >= (maxCount ?? MaxExpandedOccurrencesPerEvent))
                    {
                        return;
                    }
                }
            }
            return;
        }

        // Unsupported RRULE frequency: preserve seed occurrence if inside window.
        if (dtStartUtc + duration > rangeStartUtc && dtStartUtc < rangeEndUtc)
        {
            results.Add(
                new ParsedIcsEvent(
                    uid,
                    summary,
                    dtStartUtc,
                    dtStartUtc + duration,
                    isAllDay,
                    busyState
                )
            );
        }
    }

    private static HashSet<DayOfWeek> ParseByDays(string? raw)
    {
        var result = new HashSet<DayOfWeek>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var t = token.Trim().ToUpperInvariant();
            if (t.Length < 2)
            {
                continue;
            }
            var code = t[^2..];
            var mapped = code switch
            {
                "MO" => (DayOfWeek?)DayOfWeek.Monday,
                "TU" => DayOfWeek.Tuesday,
                "WE" => DayOfWeek.Wednesday,
                "TH" => DayOfWeek.Thursday,
                "FR" => DayOfWeek.Friday,
                "SA" => DayOfWeek.Saturday,
                "SU" => DayOfWeek.Sunday,
                _ => null,
            };
            if (mapped.HasValue)
            {
                result.Add(mapped.Value);
            }
        }

        return result;
    }

    private static bool TryParseIcsDateTime(
        string paramsRaw,
        string valueRaw,
        TimeZoneInfo fallbackTz,
        out DateTimeOffset utc,
        out bool isAllDay,
        out TimeZoneInfo resolvedTz
    )
    {
        utc = default;
        isAllDay = false;
        resolvedTz = fallbackTz;

        var val = valueRaw.Trim();
        var tzidMatch = TzidRegex().Match(paramsRaw);
        if (tzidMatch.Success)
        {
            var tzName = tzidMatch.Groups[1].Value.Trim().Trim('"');
            if (TimeZoneInfo.TryFindSystemTimeZoneById(tzName, out var foundTz))
            {
                resolvedTz = foundTz;
            }
        }

        if (paramsRaw.Contains("VALUE=DATE", StringComparison.OrdinalIgnoreCase) || val.Length == 8)
        {
            if (
                DateOnly.TryParseExact(
                    val,
                    "yyyyMMdd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var dateOnly
                )
            )
            {
                isAllDay = true;
                var dt = dateOnly.ToDateTime(TimeOnly.MinValue);
                utc = new DateTimeOffset(dt, resolvedTz.GetUtcOffset(dt)).ToUniversalTime();
                return true;
            }
            return false;
        }

        if (
            val.EndsWith('Z')
            && DateTime.TryParseExact(
                val[..^1],
                "yyyyMMdd'T'HHmmss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var utcDt
            )
        )
        {
            resolvedTz = TimeZoneInfo.Utc;
            utc = new DateTimeOffset(DateTime.SpecifyKind(utcDt, DateTimeKind.Utc));
            return true;
        }

        if (
            DateTime.TryParseExact(
                val,
                "yyyyMMdd'T'HHmmss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var localDt
            )
        )
        {
            var offset = resolvedTz.GetUtcOffset(localDt);
            utc = new DateTimeOffset(localDt, offset).ToUniversalTime();
            return true;
        }

        return false;
    }

    private static bool TryParseDuration(string? raw, out TimeSpan duration)
    {
        duration = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var match = DurationRegex().Match(raw.Trim());
        if (!match.Success)
        {
            return false;
        }

        var days = match.Groups["d"].Success
            ? int.Parse(match.Groups["d"].Value, CultureInfo.InvariantCulture)
            : 0;
        var hours = match.Groups["h"].Success
            ? int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture)
            : 0;
        var mins = match.Groups["m"].Success
            ? int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture)
            : 0;
        duration = new TimeSpan(days, hours, mins, 0);
        return duration > TimeSpan.Zero;
    }

    private static string? GetFirstValue(
        Dictionary<string, List<(string Params, string Value)>> props,
        string key
    ) => props.TryGetValue(key, out var list) && list.Count > 0 ? list[0].Value : null;

    private static string UnescapeIcsText(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                var next = text[i + 1];
                switch (next)
                {
                    case 'n':
                    case 'N':
                        sb.Append(' ');
                        i++;
                        continue;
                    case '\\':
                    case ',':
                    case ';':
                        sb.Append(next);
                        i++;
                        continue;
                }
            }

            sb.Append(text[i]);
        }

        return sb.ToString().Trim();
    }

    [GeneratedRegex("TZID=([^;:]+)", RegexOptions.IgnoreCase)]
    private static partial Regex TzidRegex();

    [GeneratedRegex(
        "^P(?:(?<d>\\d+)D)?(?:T(?:(?<h>\\d+)H)?(?:(?<m>\\d+)M)?(?:\\d+S)?)?$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex DurationRegex();
}
