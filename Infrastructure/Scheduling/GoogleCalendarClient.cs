using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using App.Core.Exceptions;
using App.Core.Scheduling;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.Scheduling;

public sealed class GoogleCalendarClient(
    HttpClient httpClient,
    IOptions<GoogleCalendarOptions> options
) : IGoogleCalendarClient
{
    private const string AuthBaseUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string DefaultTokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string DefaultCalendarApiBase = "https://www.googleapis.com/calendar/v3";
    private const string CoachCalendarSummary = "Coach";

    private string TokenEndpoint =>
        string.IsNullOrWhiteSpace(options.Value.TokenEndpoint)
            ? DefaultTokenEndpoint
            : options.Value.TokenEndpoint.Trim();

    private string CalendarApiBase =>
        string.IsNullOrWhiteSpace(options.Value.CalendarApiBaseUrl)
            ? DefaultCalendarApiBase
            : options.Value.CalendarApiBaseUrl.Trim().TrimEnd('/');

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string BuildAuthorizationUrl(string redirectUri, string stateToken)
    {
        var opts = options.Value;
        var query = string.Join(
            "&",
            new[]
            {
                $"client_id={Uri.EscapeDataString(opts.ClientId)}",
                $"redirect_uri={Uri.EscapeDataString(redirectUri)}",
                "response_type=code",
                "access_type=offline",
                "prompt=consent",
                $"scope={Uri.EscapeDataString("https://www.googleapis.com/auth/calendar openid email")}",
                $"state={Uri.EscapeDataString(stateToken)}",
            }
        );

        return $"{AuthBaseUrl}?{query}";
    }

    public async Task<GoogleTokenSet> ExchangeCodeAsync(
        string code,
        string redirectUri,
        CancellationToken cancellationToken = default
    )
    {
        var opts = options.Value;
        using var content = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = opts.ClientId,
                ["client_secret"] = opts.ClientSecret,
                ["redirect_uri"] = redirectUri,
                ["grant_type"] = "authorization_code",
            }
        );

        using var response = await httpClient.PostAsync(TokenEndpoint, content, cancellationToken);
        return await ParseTokenResponseAsync(response, cancellationToken);
    }

    public async Task<GoogleTokenSet> RefreshAccessTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken = default
    )
    {
        var opts = options.Value;
        using var content = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["refresh_token"] = refreshToken,
                ["client_id"] = opts.ClientId,
                ["client_secret"] = opts.ClientSecret,
                ["grant_type"] = "refresh_token",
            }
        );

        using var response = await httpClient.PostAsync(TokenEndpoint, content, cancellationToken);
        return await ParseTokenResponseAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<GoogleCalendarListItemDto>> ListCalendarsAsync(
        string accessToken,
        CancellationToken cancellationToken = default
    )
    {
        using var req = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"{CalendarApiBase}/users/me/calendarList?minAccessRole=reader",
            accessToken
        );
        using var resp = await httpClient.SendAsync(req, cancellationToken);
        await EnsureSuccessAsync(resp, "list Google calendars", cancellationToken);

        var payload = await resp.Content.ReadFromJsonAsync<GoogleCalendarListResponse>(
            JsonOptions,
            cancellationToken
        );
        if (payload?.Items is null)
        {
            return [];
        }

        return payload
            .Items.Select(i =>
            {
                var summary =
                    !string.IsNullOrWhiteSpace(i.SummaryOverride) ? i.SummaryOverride.Trim()
                    : !string.IsNullOrWhiteSpace(i.Summary) ? i.Summary.Trim()
                    : i.Id;
                return new GoogleCalendarListItemDto(
                    i.Id,
                    summary,
                    i.BackgroundColor,
                    i.Primary ?? false,
                    false,
                    i.AccessRole
                );
            })
            .ToList();
    }

    public async Task<GoogleCalendarListItemDto> EnsureCoachCalendarAsync(
        string accessToken,
        string? existingCoachCalendarId,
        string timeZoneId,
        CancellationToken cancellationToken = default
    )
    {
        var calendars = await ListCalendarsAsync(accessToken, cancellationToken);
        if (!string.IsNullOrWhiteSpace(existingCoachCalendarId))
        {
            var matchedById = calendars.FirstOrDefault(c =>
                string.Equals(c.Id, existingCoachCalendarId, StringComparison.Ordinal)
            );
            if (matchedById is not null)
            {
                return matchedById with { IsCoachCalendar = true };
            }
        }

        var matchedByName = calendars.FirstOrDefault(c =>
            !c.IsPrimary
            && string.Equals(c.Summary, CoachCalendarSummary, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(c.AccessRole, "reader", StringComparison.OrdinalIgnoreCase)
        );
        if (matchedByName is not null)
        {
            return matchedByName with { IsCoachCalendar = true };
        }

        var createBody = new
        {
            summary = CoachCalendarSummary,
            description = "Dedicated schedule blocks managed by Coach.",
            timeZone = string.IsNullOrWhiteSpace(timeZoneId) ? "UTC" : timeZoneId,
        };

        using var req = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"{CalendarApiBase}/calendars",
            accessToken,
            createBody
        );
        using var resp = await httpClient.SendAsync(req, cancellationToken);
        await EnsureSuccessAsync(resp, "create dedicated Coach Google calendar", cancellationToken);

        var created = await resp.Content.ReadFromJsonAsync<GoogleCalendarResource>(
            JsonOptions,
            cancellationToken
        );
        if (created is null || string.IsNullOrWhiteSpace(created.Id))
        {
            throw new DomainValidationException(
                "Google Calendar API did not return an ID for the dedicated Coach calendar.",
                "Google Calendar error"
            );
        }

        return new GoogleCalendarListItemDto(
            created.Id,
            created.Summary ?? CoachCalendarSummary,
            null,
            false,
            true,
            "owner"
        );
    }

    public async Task<IReadOnlyList<GoogleExternalEventItem>> ListEventsAsync(
        string accessToken,
        string calendarId,
        DateTimeOffset timeMinUtc,
        DateTimeOffset timeMaxUtc,
        TimeZoneInfo? userTimeZone = null,
        CancellationToken cancellationToken = default
    )
    {
        var url =
            $"{CalendarApiBase}/calendars/{Uri.EscapeDataString(calendarId)}/events"
            + $"?singleEvents=true&orderBy=startTime&maxResults=250"
            + $"&timeMin={Uri.EscapeDataString(timeMinUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture))}"
            + $"&timeMax={Uri.EscapeDataString(timeMaxUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture))}";

        using var req = CreateAuthorizedRequest(HttpMethod.Get, url, accessToken);
        using var resp = await httpClient.SendAsync(req, cancellationToken);
        await EnsureSuccessAsync(
            resp,
            $"list events for calendar '{calendarId}'",
            cancellationToken
        );

        var payload = await resp.Content.ReadFromJsonAsync<GoogleEventsListResponse>(
            JsonOptions,
            cancellationToken
        );
        if (payload?.Items is null)
        {
            return [];
        }

        var effectiveTimeZone = userTimeZone ?? TimeZoneInfo.Utc;
        var results = new List<GoogleExternalEventItem>();
        foreach (var item in payload.Items)
        {
            var mapped = MapGoogleEventItem(item, calendarId, effectiveTimeZone);
            if (mapped is not null)
            {
                results.Add(mapped);
            }
        }

        return results;
    }

    public async Task<GoogleCalendarListItemDto> CreateSecondaryCalendarAsync(
        string accessToken,
        string summary,
        string? description,
        string timeZoneId,
        CancellationToken cancellationToken = default
    )
    {
        var trimmedSummary = summary?.Trim() ?? string.Empty;
        if (
            string.IsNullOrWhiteSpace(trimmedSummary)
            || string.Equals(trimmedSummary, "primary", StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new DomainValidationException(
                "Please provide a valid name for the custom Google calendar.",
                "Invalid calendar name"
            );
        }

        var createBody = new
        {
            summary = trimmedSummary,
            description = string.IsNullOrWhiteSpace(description)
                ? "Custom schedule calendar managed by Coach."
                : description.Trim(),
            timeZone = string.IsNullOrWhiteSpace(timeZoneId) ? "UTC" : timeZoneId,
        };

        using var req = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"{CalendarApiBase}/calendars",
            accessToken,
            createBody
        );
        using var resp = await httpClient.SendAsync(req, cancellationToken);
        await EnsureSuccessAsync(resp, "create custom Google calendar", cancellationToken);

        var created = await resp.Content.ReadFromJsonAsync<GoogleCalendarResource>(
            JsonOptions,
            cancellationToken
        );
        if (created is null || string.IsNullOrWhiteSpace(created.Id))
        {
            throw new DomainValidationException(
                "Google Calendar API did not return an ID for the custom calendar.",
                "Google Calendar error"
            );
        }

        return new GoogleCalendarListItemDto(
            created.Id,
            created.Summary ?? trimmedSummary,
            null,
            false,
            false,
            "owner"
        );
    }

    public async Task ShareCalendarWithUserAsync(
        string accessToken,
        string calendarId,
        string userEmail,
        string role = "writer",
        CancellationToken cancellationToken = default
    )
    {
        EnsureWritableSecondaryCalendarId(calendarId);

        var trimmedEmail = userEmail?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedEmail))
        {
            throw new DomainValidationException(
                "A valid email address is required to share a Google calendar.",
                "Invalid email address"
            );
        }

        var normalizedRole = role?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedRole is not ("writer" or "reader"))
        {
            throw new DomainValidationException(
                "Calendar share role must be 'writer' or 'reader'.",
                "Invalid share role"
            );
        }

        var body = new
        {
            role = normalizedRole,
            scope = new { type = "user", value = trimmedEmail },
        };

        var url =
            $"{CalendarApiBase}/calendars/{Uri.EscapeDataString(calendarId)}/acl?sendNotifications=true";
        using var req = CreateAuthorizedRequest(HttpMethod.Post, url, accessToken, body);
        using var resp = await httpClient.SendAsync(req, cancellationToken);
        await EnsureSuccessAsync(
            resp,
            $"share Google calendar with '{trimmedEmail}'",
            cancellationToken
        );
    }

    public async Task<GoogleExternalEventItem?> GetCoachEventAsync(
        string accessToken,
        string coachCalendarId,
        string externalEventId,
        TimeZoneInfo? userTimeZone = null,
        CancellationToken cancellationToken = default
    )
    {
        EnsureWritableSecondaryCalendarId(coachCalendarId);

        var url =
            $"{CalendarApiBase}/calendars/{Uri.EscapeDataString(coachCalendarId)}/events/{Uri.EscapeDataString(externalEventId)}";
        using var req = CreateAuthorizedRequest(HttpMethod.Get, url, accessToken);
        using var resp = await httpClient.SendAsync(req, cancellationToken);

        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return null;
        }

        await EnsureSuccessAsync(resp, "get Coach calendar event", cancellationToken);
        var item = await resp.Content.ReadFromJsonAsync<GoogleEventItem>(
            JsonOptions,
            cancellationToken
        );
        return item is null
            ? null
            : MapGoogleEventItem(item, coachCalendarId, userTimeZone ?? TimeZoneInfo.Utc);
    }

    public async Task<string> UpsertCoachEventAsync(
        string accessToken,
        string coachCalendarId,
        GoogleCalendarEventInput input,
        CancellationToken cancellationToken = default
    )
    {
        EnsureWritableSecondaryCalendarId(coachCalendarId);

        var reminder = input.Reminder ?? GoogleCalendarEventReminder.CalendarDefault;
        var remindersPayload =
            reminder.UseDefault ? new GoogleEventRemindersPayload(true)
            : reminder.PopupMinutesBefore.HasValue
                ? new GoogleEventRemindersPayload(
                    false,
                    [
                        new GoogleEventReminderOverridePayload(
                            "popup",
                            Math.Clamp(
                                reminder.PopupMinutesBefore.Value,
                                CalendarReminderResolver.MinReminderMinutes,
                                CalendarReminderResolver.MaxReminderMinutes
                            )
                        ),
                    ]
                )
            : new GoogleEventRemindersPayload(false, []);

        var body = new
        {
            summary = input.Summary,
            description = input.Description ?? "Managed by Coach",
            start = new
            {
                dateTime = input.StartUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                timeZone = "UTC",
            },
            end = new
            {
                dateTime = input.EndUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                timeZone = "UTC",
            },
            reminders = remindersPayload,
            extendedProperties = new { @private = new { coachManaged = "true" } },
        };

        var hasExisting = !string.IsNullOrWhiteSpace(input.ExistingEventId);
        var url = hasExisting
            ? $"{CalendarApiBase}/calendars/{Uri.EscapeDataString(coachCalendarId)}/events/{Uri.EscapeDataString(input.ExistingEventId!)}"
            : $"{CalendarApiBase}/calendars/{Uri.EscapeDataString(coachCalendarId)}/events";

        using var req = CreateAuthorizedRequest(
            hasExisting ? HttpMethod.Put : HttpMethod.Post,
            url,
            accessToken,
            body
        );
        using var resp = await httpClient.SendAsync(req, cancellationToken);

        // If an edited Coach event was manually removed on Google side, recreate it cleanly.
        if (hasExisting && resp.StatusCode == HttpStatusCode.NotFound)
        {
            using var postReq = CreateAuthorizedRequest(
                HttpMethod.Post,
                $"{CalendarApiBase}/calendars/{Uri.EscapeDataString(coachCalendarId)}/events",
                accessToken,
                body
            );
            using var postResp = await httpClient.SendAsync(postReq, cancellationToken);
            await EnsureSuccessAsync(postResp, "create Coach calendar event", cancellationToken);
            var recreated = await postResp.Content.ReadFromJsonAsync<GoogleEventItem>(
                JsonOptions,
                cancellationToken
            );
            return recreated?.Id ?? throw new InvalidOperationException("Missing event ID.");
        }

        await EnsureSuccessAsync(resp, "upsert Coach calendar event", cancellationToken);
        var saved = await resp.Content.ReadFromJsonAsync<GoogleEventItem>(
            JsonOptions,
            cancellationToken
        );
        return saved?.Id ?? throw new InvalidOperationException("Missing event ID from Google.");
    }

    public async Task DeleteCoachEventAsync(
        string accessToken,
        string coachCalendarId,
        string externalEventId,
        CancellationToken cancellationToken = default
    )
    {
        EnsureWritableSecondaryCalendarId(coachCalendarId);

        var url =
            $"{CalendarApiBase}/calendars/{Uri.EscapeDataString(coachCalendarId)}/events/{Uri.EscapeDataString(externalEventId)}";
        using var req = CreateAuthorizedRequest(HttpMethod.Delete, url, accessToken);
        using var resp = await httpClient.SendAsync(req, cancellationToken);
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return;
        }

        await EnsureSuccessAsync(resp, "delete Coach calendar event", cancellationToken);
    }

    private static void EnsureWritableSecondaryCalendarId(string calendarId)
    {
        if (
            string.IsNullOrWhiteSpace(calendarId)
            || string.Equals(calendarId.Trim(), "primary", StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new InvalidOperationException(
                "Coach refuses to write calendar events to the user's primary calendar or an invalid calendar ID."
            );
        }
    }

    private static HttpRequestMessage CreateAuthorizedRequest(
        HttpMethod method,
        string url,
        string accessToken,
        object? jsonBody = null
    )
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (jsonBody is not null)
        {
            req.Content = new StringContent(
                JsonSerializer.Serialize(jsonBody, JsonOptions),
                Encoding.UTF8,
                "application/json"
            );
        }
        return req;
    }

    private async Task<GoogleTokenSet> ParseTokenResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        await EnsureSuccessAsync(response, "exchange Google OAuth token", cancellationToken);
        var payload = await response.Content.ReadFromJsonAsync<GoogleTokenResponse>(
            JsonOptions,
            cancellationToken
        );
        if (payload is null || string.IsNullOrWhiteSpace(payload.AccessToken))
        {
            throw new DomainValidationException(
                "Google OAuth did not return an access token.",
                "Google OAuth error"
            );
        }

        DateTimeOffset? expiresAt =
            payload.ExpiresIn > 0 ? DateTimeOffset.UtcNow.AddSeconds(payload.ExpiresIn) : null;
        var email = ExtractEmailFromJwtPayload(payload.IdToken);

        return new GoogleTokenSet(payload.AccessToken, payload.RefreshToken, expiresAt, email);
    }

    private static string? ExtractEmailFromJwtPayload(string? jwt)
    {
        if (string.IsNullOrWhiteSpace(jwt))
        {
            return null;
        }

        var segments = jwt.Split('.');
        if (segments.Length < 2)
        {
            return null;
        }

        try
        {
            var padded = segments[1].Replace('-', '+').Replace('_', '/');
            var mod = padded.Length % 4;
            if (mod > 0)
            {
                padded = padded.PadRight(padded.Length + (4 - mod), '=');
            }

            var bytes = Convert.FromBase64String(padded);
            using var doc = JsonDocument.Parse(bytes);
            return doc.RootElement.TryGetProperty("email", out var prop) ? prop.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseEventBounds(
        GoogleEventDateTime? start,
        GoogleEventDateTime? end,
        TimeZoneInfo userTimeZone,
        out DateTimeOffset startUtc,
        out DateTimeOffset endUtc,
        out bool isAllDay
    )
    {
        startUtc = default;
        endUtc = default;
        isAllDay = false;

        if (start is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(start.Date))
        {
            if (
                !DateOnly.TryParseExact(
                    start.Date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var startDate
                )
            )
            {
                return false;
            }

            isAllDay = true;
            startUtc = DeterministicScheduler.LocalToUtc(
                startDate,
                TimeOnly.MinValue,
                userTimeZone
            );
            if (
                !string.IsNullOrWhiteSpace(end?.Date)
                && DateOnly.TryParseExact(
                    end.Date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var endDate
                )
                && endDate > startDate
            )
            {
                endUtc = DeterministicScheduler.LocalToUtc(
                    endDate,
                    TimeOnly.MinValue,
                    userTimeZone
                );
            }
            else
            {
                endUtc = DeterministicScheduler.LocalToUtc(
                    startDate.AddDays(1),
                    TimeOnly.MinValue,
                    userTimeZone
                );
            }

            return true;
        }

        if (
            !string.IsNullOrWhiteSpace(start.DateTime)
            && DateTimeOffset.TryParse(
                start.DateTime,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsedStart
            )
        )
        {
            startUtc = parsedStart.ToUniversalTime();
            if (
                !string.IsNullOrWhiteSpace(end?.DateTime)
                && DateTimeOffset.TryParse(
                    end.DateTime,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var parsedEnd
                )
                && parsedEnd > parsedStart
            )
            {
                endUtc = parsedEnd.ToUniversalTime();
            }
            else
            {
                endUtc = startUtc.AddMinutes(30);
            }

            return true;
        }

        return false;
    }

    private static GoogleExternalEventItem? MapGoogleEventItem(
        GoogleEventItem item,
        string calendarId,
        TimeZoneInfo userTimeZone
    )
    {
        if (string.Equals(item.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (
            !TryParseEventBounds(
                item.Start,
                item.End,
                userTimeZone,
                out var startUtc,
                out var endUtc,
                out var isAllDay
            )
        )
        {
            return null;
        }

        var busy =
            string.Equals(item.Transparency, "transparent", StringComparison.OrdinalIgnoreCase)
                ? ExternalEventBusyState.Free
            : string.Equals(item.Status, "tentative", StringComparison.OrdinalIgnoreCase)
                ? ExternalEventBusyState.Tentative
            : ExternalEventBusyState.Busy;

        return new GoogleExternalEventItem(
            item.Id,
            calendarId,
            string.IsNullOrWhiteSpace(item.Summary) ? "Busy" : item.Summary.Trim(),
            startUtc,
            endUtc,
            isAllDay,
            busy
        );
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        string actionDescription,
        CancellationToken cancellationToken
    )
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var snippet = body.Length > 300 ? body[..300] : body;
        throw new DomainValidationException(
            $"Failed to {actionDescription} (HTTP {(int)response.StatusCode}): {snippet}",
            "Google Calendar request failed"
        );
    }

    private sealed class GoogleTokenResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = string.Empty;

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }

        [JsonPropertyName("id_token")]
        public string? IdToken { get; set; }
    }

    private sealed class GoogleCalendarListResponse
    {
        public List<GoogleCalendarListEntry>? Items { get; set; }
    }

    private sealed class GoogleCalendarListEntry
    {
        public string Id { get; set; } = string.Empty;
        public string? Summary { get; set; }
        public string? SummaryOverride { get; set; }
        public string? BackgroundColor { get; set; }
        public bool? Primary { get; set; }
        public string? AccessRole { get; set; }
    }

    private sealed class GoogleCalendarResource
    {
        public string Id { get; set; } = string.Empty;
        public string? Summary { get; set; }
    }

    private sealed class GoogleEventsListResponse
    {
        public List<GoogleEventItem>? Items { get; set; }
    }

    private sealed class GoogleEventItem
    {
        public string Id { get; set; } = string.Empty;
        public string? Summary { get; set; }
        public string? Status { get; set; }
        public string? Transparency { get; set; }
        public GoogleEventDateTime? Start { get; set; }
        public GoogleEventDateTime? End { get; set; }
    }

    private sealed class GoogleEventDateTime
    {
        public string? Date { get; set; }
        public string? DateTime { get; set; }
    }

    private sealed record GoogleEventRemindersPayload(
        bool UseDefault,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            IReadOnlyList<GoogleEventReminderOverridePayload>? Overrides = null
    );

    private sealed record GoogleEventReminderOverridePayload(string Method, int Minutes);
}
