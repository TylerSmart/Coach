using App.Core.Coach;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("sharing")]
[Authorize]
public sealed class SharingController(ISharingService sharingService) : CoachApiControllerBase
{
    [HttpGet("invitations")]
    [ProducesResponseType(typeof(IReadOnlyList<ShareInvitationDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetPendingInvitations(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await sharingService.GetPendingInvitationsAsync(CurrentUserId, cancellationToken))
        );

    [HttpPost("invitations/{shareId:guid}/respond")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> RespondToInvitation(
        Guid shareId,
        [FromBody] RespondToShareInvitationRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            await sharingService.RespondToInvitationAsync(
                CurrentUserId,
                shareId,
                request,
                cancellationToken
            );
            return NoContent();
        });

    [HttpGet("collaborators")]
    [ProducesResponseType(
        typeof(IReadOnlyList<CollaboratorSuggestionDto>),
        StatusCodes.Status200OK
    )]
    public Task<IActionResult> GetCollaborators(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await sharingService.GetCollaboratorSuggestionsAsync(
                    CurrentUserId,
                    cancellationToken
                )
            )
        );

    [HttpGet("goals/{goalId:guid}/members")]
    [ProducesResponseType(typeof(SharedItemMembersDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> GetGoalMembers(Guid goalId, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await sharingService.GetGoalMembersAsync(CurrentUserId, goalId, cancellationToken))
        );

    [HttpPost("goals/{goalId:guid}/invite")]
    [ProducesResponseType(typeof(SharedMemberDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> InviteToGoal(
        Guid goalId,
        [FromBody] InviteShareMemberRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var member = await sharingService.InviteToGoalAsync(
                CurrentUserId,
                goalId,
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, member);
        });

    [HttpPut("goals/{goalId:guid}/members/{memberUserId:guid}")]
    [ProducesResponseType(typeof(SharedMemberDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> UpdateGoalMemberRole(
        Guid goalId,
        Guid memberUserId,
        [FromBody] UpdateShareMemberRoleRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await sharingService.UpdateGoalMemberRoleAsync(
                    CurrentUserId,
                    goalId,
                    memberUserId,
                    request,
                    cancellationToken
                )
            )
        );

    [HttpDelete("goals/{goalId:guid}/members/{memberUserId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> RemoveGoalMember(
        Guid goalId,
        Guid memberUserId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var removed = await sharingService.RemoveGoalMemberAsync(
                CurrentUserId,
                goalId,
                memberUserId,
                cancellationToken
            );
            return removed ? NoContent() : NotFound();
        });

    [HttpPost("goals/{goalId:guid}/leave")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> LeaveGoal(Guid goalId, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var left = await sharingService.LeaveGoalAsync(
                CurrentUserId,
                goalId,
                cancellationToken
            );
            return left ? NoContent() : NotFound();
        });

    [HttpGet("habits/{habitId:guid}/members")]
    [ProducesResponseType(typeof(SharedItemMembersDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> GetHabitMembers(Guid habitId, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await sharingService.GetHabitMembersAsync(CurrentUserId, habitId, cancellationToken))
        );

    [HttpPost("habits/{habitId:guid}/invite")]
    [ProducesResponseType(typeof(SharedMemberDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> InviteToHabit(
        Guid habitId,
        [FromBody] InviteShareMemberRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var member = await sharingService.InviteToHabitAsync(
                CurrentUserId,
                habitId,
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, member);
        });

    [HttpPut("habits/{habitId:guid}/members/{memberUserId:guid}")]
    [ProducesResponseType(typeof(SharedMemberDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> UpdateHabitMemberRole(
        Guid habitId,
        Guid memberUserId,
        [FromBody] UpdateShareMemberRoleRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await sharingService.UpdateHabitMemberRoleAsync(
                    CurrentUserId,
                    habitId,
                    memberUserId,
                    request,
                    cancellationToken
                )
            )
        );

    [HttpDelete("habits/{habitId:guid}/members/{memberUserId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> RemoveHabitMember(
        Guid habitId,
        Guid memberUserId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var removed = await sharingService.RemoveHabitMemberAsync(
                CurrentUserId,
                habitId,
                memberUserId,
                cancellationToken
            );
            return removed ? NoContent() : NotFound();
        });

    [HttpPost("habits/{habitId:guid}/leave")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> LeaveHabit(Guid habitId, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var left = await sharingService.LeaveHabitAsync(
                CurrentUserId,
                habitId,
                cancellationToken
            );
            return left ? NoContent() : NotFound();
        });

    [HttpPut("habits/{habitId:guid}/mode")]
    [ProducesResponseType(typeof(SharedItemMembersDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> UpdateHabitSharingMode(
        Guid habitId,
        [FromBody] UpdateHabitSharingModeRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await sharingService.UpdateHabitSharingModeAsync(
                    CurrentUserId,
                    habitId,
                    request,
                    cancellationToken
                )
            )
        );
}
