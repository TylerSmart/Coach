using App.Core.Coach;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("preferences")]
[Authorize]
public sealed class CoachPreferencesController(ICoachPreferencesService preferencesService)
    : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(UserCoachPreferencesDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await preferencesService.GetAsync(CurrentUserId, cancellationToken))
        );

    [HttpPut]
    [ProducesResponseType(typeof(UserCoachPreferencesDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> Update(
        [FromBody] UpdateCoachPreferencesRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await preferencesService.UpdateAsync(CurrentUserId, request, cancellationToken))
        );
}
