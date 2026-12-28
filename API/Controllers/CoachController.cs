using App.Core.Ai;
using App.Core.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("coach")]
[Authorize]
public sealed class CoachController(ICoachAiService coachAiService) : CoachApiControllerBase
{
    [HttpGet("status")]
    [ProducesResponseType(typeof(CoachAiStatusDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetStatus(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await coachAiService.GetStatusAsync(CurrentUserId, cancellationToken))
        );

    [HttpPost("architect")]
    [ProducesResponseType(typeof(CoachAiJobDto), StatusCodes.Status200OK)]
    public Task<IActionResult> EnqueueGoalArchitect(
        [FromBody] GoalArchitectRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.EnqueueGoalArchitectAsync(
                    CurrentUserId,
                    request,
                    cancellationToken
                )
            )
        );

    [HttpGet("jobs")]
    [ProducesResponseType(typeof(IReadOnlyList<CoachAiJobDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> ListJobs(
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await coachAiService.ListJobsAsync(CurrentUserId, limit, cancellationToken))
        );

    [HttpGet("jobs/{jobId:guid}")]
    [ProducesResponseType(typeof(CoachAiJobDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetJob(Guid jobId, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.GetJobAsync(CurrentUserId, jobId, cancellationToken)
                    ?? throw new NotFoundException($"Job '{jobId}' was not found.")
            )
        );

    [HttpGet("briefs")]
    [ProducesResponseType(typeof(IReadOnlyList<WeeklyCoachingBriefDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetWeeklyBriefs(
        [FromQuery] int limit = 12,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await coachAiService.GetWeeklyBriefsAsync(CurrentUserId, limit, cancellationToken))
        );

    [HttpGet("briefs/latest")]
    [ProducesResponseType(typeof(WeeklyCoachingBriefDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetLatestWeeklyBrief(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var latest = await coachAiService.GetLatestWeeklyBriefAsync(
                CurrentUserId,
                cancellationToken
            );
            return latest is null ? NoContent() : Ok(latest);
        });

    [HttpPost("briefs/generate")]
    [ProducesResponseType(typeof(CoachAiJobDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GenerateWeeklyBrief(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await coachAiService.EnqueueWeeklyBriefAsync(CurrentUserId, cancellationToken))
        );

    [HttpGet("proposals")]
    [ProducesResponseType(typeof(IReadOnlyList<CoachProposalDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> ListProposals(
        [FromQuery] CoachProposalStatus? status = null,
        CancellationToken cancellationToken = default
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await coachAiService.ListProposalsAsync(CurrentUserId, status, cancellationToken))
        );

    [HttpPost("proposals/{proposalId:guid}/respond")]
    [ProducesResponseType(typeof(RespondToProposalResultDto), StatusCodes.Status200OK)]
    public Task<IActionResult> RespondToProposal(
        Guid proposalId,
        [FromBody] RespondToProposalRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.RespondToProposalAsync(
                    CurrentUserId,
                    proposalId,
                    request.Accept,
                    cancellationToken
                ) ?? throw new NotFoundException($"Proposal '{proposalId}' was not found.")
            )
        );

    [HttpGet("conversations")]
    [ProducesResponseType(typeof(IReadOnlyList<CoachConversationDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetConversations(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await coachAiService.GetConversationsAsync(CurrentUserId, cancellationToken))
        );

    [HttpPost("conversations")]
    [ProducesResponseType(typeof(CoachConversationDto), StatusCodes.Status201Created)]
    public Task<IActionResult> CreateConversation(
        [FromBody] CreateConversationRequest? request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await coachAiService.CreateConversationAsync(
                CurrentUserId,
                request ?? new CreateConversationRequest(),
                cancellationToken
            );
            return Created($"/api/coach/conversations/{created.Id}", created);
        });

    [HttpGet("conversations/{conversationId:guid}/messages")]
    [ProducesResponseType(typeof(IReadOnlyList<CoachMessageDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetMessages(
        Guid conversationId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.GetMessagesAsync(
                    CurrentUserId,
                    conversationId,
                    cancellationToken
                ) ?? throw new NotFoundException($"Conversation '{conversationId}' was not found.")
            )
        );

    [HttpPost("conversations/{conversationId:guid}/messages")]
    [ProducesResponseType(typeof(SendCoachMessageResponseDto), StatusCodes.Status200OK)]
    public Task<IActionResult> SendMessage(
        Guid conversationId,
        [FromBody] SendCoachMessageRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.SendMessageAsync(
                    CurrentUserId,
                    conversationId,
                    request,
                    cancellationToken
                ) ?? throw new NotFoundException($"Conversation '{conversationId}' was not found.")
            )
        );

    [HttpDelete("conversations/{conversationId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> DeleteConversation(
        Guid conversationId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            if (
                !await coachAiService.DeleteConversationAsync(
                    CurrentUserId,
                    conversationId,
                    cancellationToken
                )
            )
            {
                throw new NotFoundException($"Conversation '{conversationId}' was not found.");
            }
            return NoContent();
        });

    [HttpPost("schedule-advice")]
    [ProducesResponseType(typeof(ScheduleAdviceResponseDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetScheduleAdvice(
        [FromBody] ScheduleAdviceRequest? request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.GetScheduleAdviceAsync(
                    CurrentUserId,
                    request ?? new ScheduleAdviceRequest(),
                    cancellationToken
                )
            )
        );

    [HttpPost("sos-pep-talk")]
    [ProducesResponseType(typeof(SosPepTalkResponseDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetSosPepTalk(
        [FromBody] SosPepTalkRequest? request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.GetSosPepTalkAsync(
                    CurrentUserId,
                    request ?? new SosPepTalkRequest(),
                    cancellationToken
                )
            )
        );

    [HttpPost("morning-motivation/test")]
    [ProducesResponseType(typeof(MorningMotivationResultDto), StatusCodes.Status200OK)]
    public Task<IActionResult> SendTestMorningMotivation(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await coachAiService.TrySendMorningMotivationAsync(
                    CurrentUserId,
                    localDate: null,
                    isTest: true,
                    cancellationToken
                )
            )
        );
}
