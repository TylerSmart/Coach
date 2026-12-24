using App.Core.Scheduling;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("schedule")]
[Authorize]
public sealed class ScheduleController(IScheduleService scheduleService) : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(DayScheduleDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetSchedule(
        [FromQuery] DateOnly? startDate = null,
        [FromQuery] int days = 1,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await scheduleService.GetScheduleAsync(
                    CurrentUserId,
                    startDate,
                    days,
                    cancellationToken
                )
            )
        );

    [HttpPost("propose")]
    [ProducesResponseType(typeof(DayScheduleDto), StatusCodes.Status200OK)]
    public Task<IActionResult> ProposeSchedule(
        [FromBody] ProposeScheduleRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await scheduleService.ProposeScheduleAsync(
                    CurrentUserId,
                    request,
                    cancellationToken
                )
            )
        );

    [HttpPost("confirm")]
    [ProducesResponseType(typeof(DayScheduleDto), StatusCodes.Status200OK)]
    public Task<IActionResult> ConfirmBlocks(
        [FromBody] ConfirmScheduleBlocksRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await scheduleService.ConfirmBlocksAsync(CurrentUserId, request, cancellationToken))
        );

    [HttpPost("blocks")]
    [ProducesResponseType(typeof(ScheduledBlockDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> CreateBlock(
        [FromBody] CreateOrUpdateBlockRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await scheduleService.CreateBlockAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return CreatedAtAction(
                nameof(GetSchedule),
                new { startDate = created.LocalDate },
                created
            );
        });

    [HttpPut("blocks/{id:guid}")]
    [ProducesResponseType(typeof(ScheduledBlockDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> UpdateBlock(
        Guid id,
        [FromBody] CreateOrUpdateBlockRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await scheduleService.UpdateBlockAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return updated is null ? NotFound() : Ok(updated);
        });

    [HttpDelete("blocks/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> DeleteBlock(Guid id, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var deleted = await scheduleService.DeleteBlockAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        });

    [HttpGet("conflicts")]
    [ProducesResponseType(typeof(IReadOnlyList<ScheduledBlockDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> ListConflicts(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await scheduleService.ListConflictsAsync(CurrentUserId, cancellationToken))
        );

    [HttpPost("conflicts/{blockId:guid}/resolve")]
    [ProducesResponseType(typeof(ScheduledBlockDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> ResolveConflict(
        Guid blockId,
        [FromBody] ResolveConflictRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await scheduleService.ResolveConflictAsync(
                CurrentUserId,
                blockId,
                request,
                cancellationToken
            );
            return updated is null ? NotFound() : Ok(updated);
        });

    [HttpPost("conflicts/{blockId:guid}/restore")]
    [ProducesResponseType(typeof(ScheduledBlockDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> RestoreIgnoredConflicts(
        Guid blockId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await scheduleService.RestoreIgnoredConflictsAsync(
                CurrentUserId,
                blockId,
                cancellationToken
            );
            return updated is null ? NotFound() : Ok(updated);
        });

    [HttpPost("blocks/{blockId:guid}/complete")]
    [ProducesResponseType(typeof(ScheduledBlockDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> CompleteBlock(
        Guid blockId,
        [FromBody(
            EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow
        )]
            CompleteScheduledBlockRequest? request = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await scheduleService.CompleteBlockAsync(
                CurrentUserId,
                blockId,
                request,
                cancellationToken
            );
            return updated is null ? NotFound() : Ok(updated);
        });

    [HttpPost("blocks/{blockId:guid}/reschedule")]
    [ProducesResponseType(typeof(ScheduledBlockDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> RescheduleBlock(
        Guid blockId,
        [FromBody] RescheduleBlockRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await scheduleService.RescheduleBlockAsync(
                CurrentUserId,
                blockId,
                request,
                cancellationToken
            );
            return updated is null ? NotFound() : Ok(updated);
        });
}
