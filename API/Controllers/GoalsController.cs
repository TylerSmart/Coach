using App.Core.Coach;
using App.Core.Scheduling;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("goals")]
[Authorize]
public sealed class GoalsController(IGoalService goalService, IScheduleService scheduleService)
    : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<GoalDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAll(
        [FromQuery] GoalStatus? status = null,
        [FromQuery] Guid? lifeAreaId = null,
        [FromQuery] bool includeArchived = false,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await goalService.GetGoalsAsync(
                    CurrentUserId,
                    status,
                    lifeAreaId,
                    includeArchived,
                    cancellationToken
                )
            )
        );

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(GoalDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var goal = await goalService.GetGoalByIdAsync(CurrentUserId, id, cancellationToken);
            return goal is not null ? Ok(goal) : NotFound();
        });

    [HttpPost]
    [ProducesResponseType(typeof(GoalDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> Create(
        [FromBody] UpsertGoalRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await goalService.CreateGoalAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        });

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(GoalDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> Update(
        Guid id,
        [FromBody] UpsertGoalRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await goalService.UpdateGoalAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            if (updated is null)
            {
                return NotFound();
            }

            await scheduleService.RecalculateConflictsAsync(
                CurrentUserId,
                notifyUser: false,
                cancellationToken
            );
            return Ok(updated);
        });

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var deleted = await goalService.DeleteGoalAsync(CurrentUserId, id, cancellationToken);
            return deleted ? NoContent() : NotFound();
        });

    [HttpPost("{goalId:guid}/milestones")]
    [ProducesResponseType(typeof(GoalMilestoneDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> CreateMilestone(
        Guid goalId,
        [FromBody] UpsertGoalMilestoneRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var milestone = await goalService.CreateMilestoneAsync(
                CurrentUserId,
                goalId,
                request,
                cancellationToken
            );
            return Created($"/api/goals/{goalId}/milestones/{milestone.Id}", milestone);
        });

    [HttpPut("{goalId:guid}/milestones/{milestoneId:guid}")]
    [ProducesResponseType(typeof(GoalMilestoneDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> UpdateMilestone(
        Guid goalId,
        Guid milestoneId,
        [FromBody] UpsertGoalMilestoneRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await goalService.UpdateMilestoneAsync(
                CurrentUserId,
                goalId,
                milestoneId,
                request,
                cancellationToken
            );
            return updated is not null ? Ok(updated) : NotFound();
        });

    [HttpPost("milestones/{milestoneId:guid}/toggle")]
    [ProducesResponseType(typeof(GoalMilestoneDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> ToggleMilestone(
        Guid milestoneId,
        [FromQuery] bool? isCompleted = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await goalService.ToggleMilestoneAsync(
                CurrentUserId,
                milestoneId,
                isCompleted,
                cancellationToken
            );
            return updated is not null ? Ok(updated) : NotFound();
        });

    [HttpDelete("{goalId:guid}/milestones/{milestoneId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> DeleteMilestone(
        Guid goalId,
        Guid milestoneId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var deleted = await goalService.DeleteMilestoneAsync(
                CurrentUserId,
                goalId,
                milestoneId,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        });
}
