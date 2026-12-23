using App.Core.Analytics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("analytics")]
[Authorize]
public sealed class AnalyticsController(IAnalyticsService analyticsService) : CoachApiControllerBase
{
    [HttpGet("overview")]
    [ProducesResponseType(typeof(HabitAnalyticsOverviewDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetOverview(
        [FromQuery] int days = 90,
        [FromQuery] Guid? habitId = null,
        [FromQuery] int? heatmapYear = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await analyticsService.GetOverviewAsync(
                    CurrentUserId,
                    days,
                    habitId,
                    heatmapYear,
                    cancellationToken
                )
            )
        );

    [HttpPost("ramp-up/evaluate")]
    [ProducesResponseType(typeof(RampUpEvaluationResultDto), StatusCodes.Status200OK)]
    public Task<IActionResult> EvaluateRampUps(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await analyticsService.EvaluateProgressiveRampUpsAsync(
                    CurrentUserId,
                    cancellationToken
                )
            )
        );
}
