using App.Core.Coach;
using App.Core.Scheduling;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("habits")]
[Authorize]
public sealed class HabitsController(IHabitService habitService, IScheduleService scheduleService)
    : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<HabitDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAll(
        [FromQuery] bool includeArchived = false,
        [FromQuery] Guid? lifeAreaId = null,
        [FromQuery] Guid? goalId = null,
        [FromQuery] HabitKind? kind = null,
        [FromQuery] DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await habitService.GetHabitsAsync(
                    CurrentUserId,
                    includeArchived,
                    lifeAreaId,
                    goalId,
                    kind,
                    referenceDate,
                    cancellationToken
                )
            )
        );

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(HabitDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> GetById(
        Guid id,
        [FromQuery] DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var habit = await habitService.GetHabitByIdAsync(
                CurrentUserId,
                id,
                referenceDate,
                cancellationToken
            );
            return habit is not null ? Ok(habit) : NotFound();
        });

    [HttpPost]
    [ProducesResponseType(typeof(HabitDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> Create(
        [FromBody] UpsertHabitRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await habitService.CreateHabitAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        });

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(HabitDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> Update(
        Guid id,
        [FromBody] UpsertHabitRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var updated = await habitService.UpdateHabitAsync(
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
            var deleted = await habitService.DeleteHabitAsync(CurrentUserId, id, cancellationToken);
            return deleted ? NoContent() : NotFound();
        });

    [HttpPost("{id:guid}/logs")]
    [ProducesResponseType(typeof(HabitLogDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> RecordLog(
        Guid id,
        [FromBody] RecordHabitLogRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await habitService.RecordLogAsync(CurrentUserId, id, request, cancellationToken))
        );

    [HttpDelete("{id:guid}/logs/{localDate}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> DeleteLog(
        Guid id,
        DateOnly localDate,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var deleted = await habitService.DeleteLogAsync(
                CurrentUserId,
                id,
                localDate,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        });

    [HttpGet("{id:guid}/logs")]
    [ProducesResponseType(typeof(IReadOnlyList<HabitLogDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> GetLogs(
        Guid id,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var end = toDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));
            var start = fromDate ?? end.AddDays(-90);
            return Ok(
                await habitService.GetLogsAsync(CurrentUserId, id, start, end, cancellationToken)
            );
        });

    [HttpGet("vacation-passes")]
    [ProducesResponseType(typeof(IReadOnlyList<VacationPassDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetVacationPasses(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await habitService.GetVacationPassesAsync(CurrentUserId, cancellationToken))
        );

    [HttpPost("vacation-passes")]
    [ProducesResponseType(typeof(VacationPassDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> CreateVacationPass(
        [FromBody] UpsertVacationPassRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await habitService.CreateVacationPassAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return Created($"/api/habits/vacation-passes/{created.Id}", created);
        });

    [HttpDelete("vacation-passes/{passId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> DeleteVacationPass(
        Guid passId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var deleted = await habitService.DeleteVacationPassAsync(
                CurrentUserId,
                passId,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        });
}
