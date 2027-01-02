using App.Core.Exceptions;
using App.Core.Scheduling;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("calendar")]
[Authorize]
public sealed class CalendarController(
    ICalendarIntegrationService calendarService,
    ILogger<CalendarController> logger
) : CoachApiControllerBase
{
    [HttpGet("status")]
    [ProducesResponseType(typeof(CalendarConnectionDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetStatus(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await calendarService.GetStatusAsync(CurrentUserId, cancellationToken))
        );

    [HttpGet("sources")]
    [ProducesResponseType(
        typeof(IReadOnlyList<AvailableCalendarSourceDto>),
        StatusCodes.Status200OK
    )]
    public Task<IActionResult> GetConflictSources(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await calendarService.GetAvailableConflictSourcesAsync(
                    CurrentUserId,
                    cancellationToken
                )
            )
        );

    [HttpPost("google/start")]
    [ProducesResponseType(typeof(GoogleOAuthStartResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> StartGoogleOAuth(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var callbackUri = BuildCallbackUri();
            return Ok(
                await calendarService.StartGoogleOAuthAsync(
                    CurrentUserId,
                    callbackUri,
                    cancellationToken
                )
            );
        });

    [HttpGet("google/callback")]
    [AllowAnonymous]
    public async Task<IActionResult> CompleteGoogleOAuth(
        [FromQuery] string? state = null,
        [FromQuery] string? code = null,
        [FromQuery] string? error = null,
        CancellationToken cancellationToken = default
    )
    {
        if (!string.IsNullOrWhiteSpace(error))
        {
            logger.LogWarning(
                "Google Calendar OAuth callback returned provider error {OAuthError}.",
                error
            );
            return Redirect($"/settings?tab=calendar&calendarError={Uri.EscapeDataString(error)}");
        }

        try
        {
            await calendarService.CompleteGoogleOAuthAsync(
                state ?? string.Empty,
                code ?? string.Empty,
                BuildCallbackUri(),
                cancellationToken
            );
            return Redirect("/settings?tab=calendar&connected=true");
        }
        catch (DomainValidationException ex)
        {
            logger.LogWarning(
                ex,
                "Google Calendar OAuth callback validation failed: {ErrorMessage}",
                ex.Message
            );
            return Redirect(
                $"/settings?tab=calendar&calendarError={Uri.EscapeDataString(ex.Message)}"
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Google Calendar OAuth callback failed unexpectedly.");
            return Redirect(
                $"/settings?tab=calendar&calendarError={Uri.EscapeDataString("Could not complete Google Calendar connection.")}"
            );
        }
    }

    [HttpGet("google/writable")]
    [ProducesResponseType(
        typeof(IReadOnlyList<GoogleCalendarListItemDto>),
        StatusCodes.Status200OK
    )]
    public Task<IActionResult> GetWritableGoogleCalendars(
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await calendarService.GetWritableGoogleCalendarsAsync(
                    CurrentUserId,
                    refresh,
                    cancellationToken
                )
            )
        );

    [HttpPost("google/calendars")]
    [ProducesResponseType(typeof(CreatedGoogleCalendarDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> CreateCustomGoogleCalendar(
        [FromBody] CreateCustomGoogleCalendarRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await calendarService.CreateCustomGoogleCalendarAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, created);
        });

    [HttpPut("google/calendars")]
    [ProducesResponseType(typeof(CalendarConnectionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> UpdateSelectedCalendars(
        [FromBody] UpdateSelectedCalendarsRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await calendarService.UpdateSelectedCalendarsAsync(
                    CurrentUserId,
                    request,
                    cancellationToken
                )
            )
        );

    [HttpDelete("google")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> DisconnectGoogle(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            await calendarService.DisconnectGoogleAsync(CurrentUserId, cancellationToken);
            return NoContent();
        });

    [HttpGet("ics")]
    [ProducesResponseType(typeof(IReadOnlyList<IcsSubscriptionDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetIcsSubscriptions(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await calendarService.GetIcsSubscriptionsAsync(CurrentUserId, cancellationToken))
        );

    [HttpPost("ics")]
    [ProducesResponseType(typeof(IcsSubscriptionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> CreateIcsSubscription(
        [FromBody] CreateIcsSubscriptionRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await calendarService.CreateIcsSubscriptionAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return CreatedAtAction(nameof(GetIcsSubscriptions), new { id = created.Id }, created);
        });

    [HttpPut("ics/{id:guid}")]
    [ProducesResponseType(typeof(IcsSubscriptionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> UpdateIcsSubscription(
        Guid id,
        [FromBody] UpdateIcsSubscriptionRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await calendarService.UpdateIcsSubscriptionAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return updated is null ? NotFound() : Ok(updated);
        });

    [HttpDelete("ics/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> DeleteIcsSubscription(
        Guid id,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var deleted = await calendarService.DeleteIcsSubscriptionAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        });

    [HttpPost("sync")]
    [ProducesResponseType(typeof(CalendarSyncResultDto), StatusCodes.Status200OK)]
    public Task<IActionResult> SyncNow(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await calendarService.SyncUserCalendarsAsync(CurrentUserId, cancellationToken))
        );

    private string BuildCallbackUri() =>
        $"{Request.Scheme}://{Request.Host}/api/calendar/google/callback";
}
