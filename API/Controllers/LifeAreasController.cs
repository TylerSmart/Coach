using App.Core.Coach;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("life-areas")]
[Authorize]
public sealed class LifeAreasController(ILifeAreaService lifeAreaService) : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<LifeAreaDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAll(
        [FromQuery] bool includeArchived = false,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await lifeAreaService.GetAllAsync(CurrentUserId, includeArchived, cancellationToken))
        );

    [HttpPost]
    [ProducesResponseType(typeof(LifeAreaDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> Create(
        [FromBody] UpsertLifeAreaRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await lifeAreaService.CreateAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return Created($"/api/life-areas/{created.Id}", created);
        });

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(LifeAreaDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> Update(
        Guid id,
        [FromBody] UpsertLifeAreaRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await lifeAreaService.UpdateAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return updated is not null ? Ok(updated) : NotFound();
        });

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var deleted = await lifeAreaService.DeleteAsync(CurrentUserId, id, cancellationToken);
            return deleted ? NoContent() : NotFound();
        });
}
