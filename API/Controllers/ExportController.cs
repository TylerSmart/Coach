using System.Text;
using App.Core.Analytics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("export")]
[Authorize]
public sealed class ExportController(IAnalyticsService analyticsService) : CoachApiControllerBase
{
    [HttpGet("json")]
    public Task<IActionResult> ExportJson(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var json = await analyticsService.ExportJsonAsync(CurrentUserId, cancellationToken);
            var bytes = Encoding.UTF8.GetBytes(json);
            var fileName = $"coach-export-{DateTime.UtcNow:yyyyMMdd}.json";
            return File(bytes, "application/json", fileName);
        });

    [HttpGet("csv")]
    public Task<IActionResult> ExportCsv(CancellationToken cancellationToken) =>
        ExecuteDomainAsync(async () =>
        {
            var csv = await analyticsService.ExportCsvAsync(CurrentUserId, cancellationToken);
            var bytes = Encoding.UTF8.GetBytes(csv);
            var fileName = $"coach-logs-{DateTime.UtcNow:yyyyMMdd}.csv";
            return File(bytes, "text/csv; charset=utf-8", fileName);
        });

    [HttpPost("import")]
    [RequestSizeLimit(10_485_760)]
    [ProducesResponseType(typeof(CoachImportResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> ImportJson(
        [FromBody] CoachArchiveImportRequest request,
        CancellationToken cancellationToken
    ) =>
        ExecuteDomainAsync(async () =>
            Ok(
                await analyticsService.ImportJsonAsync(
                    CurrentUserId,
                    request.ArchiveJson,
                    cancellationToken
                )
            )
        );
}
