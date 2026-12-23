using App.Core.Coach;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("routines")]
[Authorize]
public sealed class RoutineStacksController(IRoutineStackService routineStackService)
    : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<RoutineStackDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAll(
        [FromQuery] bool includeArchived = false,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await routineStackService.GetAllAsync(
                    CurrentUserId,
                    includeArchived,
                    cancellationToken
                )
            )
        );

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(RoutineStackDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var stack = await routineStackService.GetByIdAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return stack is not null ? Ok(stack) : NotFound();
        });

    [HttpPost]
    [ProducesResponseType(typeof(RoutineStackDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> Create(
        [FromBody] UpsertRoutineStackRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await routineStackService.CreateAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        });

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(RoutineStackDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> Update(
        Guid id,
        [FromBody] UpsertRoutineStackRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await routineStackService.UpdateAsync(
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
            var deleted = await routineStackService.DeleteAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        });
}
