using App.Core.Coach;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("today")]
[Authorize]
public sealed class TodayController(ITodayService todayService) : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(TodayPlanDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetToday(
        [FromQuery] DateOnly? date = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await todayService.GetTodayPlanAsync(CurrentUserId, date, cancellationToken))
        );

    [HttpPut("check-in")]
    [ProducesResponseType(typeof(DailyCheckInDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> UpsertCheckIn(
        [FromBody] UpsertDailyCheckInRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await todayService.UpsertDailyCheckInAsync(
                    CurrentUserId,
                    request,
                    cancellationToken
                )
            )
        );

    [HttpGet("sos")]
    [ProducesResponseType(typeof(SosRescueContextDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> GetSosContext(
        [FromQuery] Guid? habitId = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await todayService.GetSosRescueContextAsync(
                    CurrentUserId,
                    habitId,
                    cancellationToken
                )
            )
        );

    [HttpPost("offline-sync")]
    [ProducesResponseType(typeof(OfflineSyncBatchResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> SyncOfflineBatch(
        [FromBody] OfflineSyncBatchRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await todayService.ProcessOfflineSyncBatchAsync(
                    CurrentUserId,
                    request,
                    cancellationToken
                )
            )
        );
}
