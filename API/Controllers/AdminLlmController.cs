using App.API.Authentication;
using App.Core.Ai;
using App.Core.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("admin/llm")]
[Authorize(
    Policy = App.API
        .Authentication
        .AuthenticationServiceCollectionExtensions
        .AdminAuthorizationPolicy
)]
public sealed class AdminLlmController(ILlmSettingsService llmSettingsService)
    : CoachApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(LlmSettingsOverviewDto), StatusCodes.Status200OK)]
    public Task<IActionResult> GetOverview(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
            Ok(await llmSettingsService.GetOverviewAsync(cancellationToken))
        );

    [HttpPost("connections")]
    [ProducesResponseType(typeof(LlmConnectionDto), StatusCodes.Status201Created)]
    public Task<IActionResult> CreateConnection(
        [FromBody] UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await llmSettingsService.CreateConnectionAsync(
                request,
                cancellationToken
            );
            return Created($"/api/admin/llm/connections/{created.Id}", created);
        });

    [HttpPut("connections/{connectionId:guid}")]
    [ProducesResponseType(typeof(LlmConnectionDto), StatusCodes.Status200OK)]
    public Task<IActionResult> UpdateConnection(
        Guid connectionId,
        [FromBody] UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await llmSettingsService.UpdateConnectionAsync(
                    connectionId,
                    request,
                    cancellationToken
                ) ?? throw new NotFoundException($"LLM connection '{connectionId}' was not found.")
            )
        );

    [HttpDelete("connections/{connectionId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> DeleteConnection(
        Guid connectionId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            if (!await llmSettingsService.DeleteConnectionAsync(connectionId, cancellationToken))
            {
                throw new NotFoundException($"LLM connection '{connectionId}' was not found.");
            }
            return NoContent();
        });

    [HttpPost("connections/{connectionId:guid}/probe")]
    [ProducesResponseType(typeof(LlmConnectionTestResultDto), StatusCodes.Status200OK)]
    public Task<IActionResult> ProbeConnection(
        Guid connectionId,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await llmSettingsService.ProbeConnectionAsync(connectionId, cancellationToken))
        );

    [HttpPost("connections/probe")]
    [ProducesResponseType(typeof(LlmConnectionTestResultDto), StatusCodes.Status200OK)]
    public Task<IActionResult> ProbeAdHoc(
        [FromBody] UpsertLlmConnectionRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await llmSettingsService.ProbeAdHocAsync(request, cancellationToken))
        );

    [HttpPost("connections/test")]
    [ProducesResponseType(typeof(LlmConnectionTestResultDto), StatusCodes.Status200OK)]
    public Task<IActionResult> TestConnection(
        [FromBody] TestLlmConnectionRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await llmSettingsService.TestConnectionAsync(request, cancellationToken))
        );

    [HttpPost("models")]
    [ProducesResponseType(typeof(LlmModelConfigurationDto), StatusCodes.Status201Created)]
    public Task<IActionResult> CreateModel(
        [FromBody] UpsertLlmModelConfigurationRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await llmSettingsService.CreateModelAsync(request, cancellationToken);
            return Created($"/api/admin/llm/models/{created.Id}", created);
        });

    [HttpPut("models/{modelId:guid}")]
    [ProducesResponseType(typeof(LlmModelConfigurationDto), StatusCodes.Status200OK)]
    public Task<IActionResult> UpdateModel(
        Guid modelId,
        [FromBody] UpsertLlmModelConfigurationRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await llmSettingsService.UpdateModelAsync(modelId, request, cancellationToken)
                    ?? throw new NotFoundException($"Model '{modelId}' was not found.")
            )
        );

    [HttpDelete("models/{modelId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> DeleteModel(Guid modelId, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            if (!await llmSettingsService.DeleteModelAsync(modelId, cancellationToken))
            {
                throw new NotFoundException($"Model '{modelId}' was not found.");
            }
            return NoContent();
        });

    [HttpPost("profiles")]
    [ProducesResponseType(typeof(LlmModelProfileDto), StatusCodes.Status201Created)]
    public Task<IActionResult> CreateProfile(
        [FromBody] UpsertLlmModelProfileRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
        {
            var created = await llmSettingsService.CreateProfileAsync(request, cancellationToken);
            return Created($"/api/admin/llm/profiles/{created.Id}", created);
        });

    [HttpPut("profiles/{profileId:guid}")]
    [ProducesResponseType(typeof(LlmModelProfileDto), StatusCodes.Status200OK)]
    public Task<IActionResult> UpdateProfile(
        Guid profileId,
        [FromBody] UpsertLlmModelProfileRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await llmSettingsService.UpdateProfileAsync(profileId, request, cancellationToken)
                    ?? throw new NotFoundException($"Profile '{profileId}' was not found.")
            )
        );

    [HttpDelete("profiles/{profileId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> DeleteProfile(Guid profileId, CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            if (!await llmSettingsService.DeleteProfileAsync(profileId, cancellationToken))
            {
                throw new NotFoundException($"Profile '{profileId}' was not found.");
            }
            return NoContent();
        });

    [HttpPut("workflows")]
    [ProducesResponseType(typeof(LlmWorkflowAssignmentsDto), StatusCodes.Status200OK)]
    public Task<IActionResult> UpdateWorkflows(
        [FromBody] UpdateLlmWorkflowAssignmentsRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(await llmSettingsService.UpdateWorkflowAssignmentsAsync(request, cancellationToken))
        );
}
