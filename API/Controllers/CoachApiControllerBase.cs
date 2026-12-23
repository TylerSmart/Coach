using System.Security.Claims;
using App.Core.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

public abstract class CoachApiControllerBase : ControllerBase
{
    protected Guid CurrentUserId =>
        Guid.TryParse(
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value,
            out var id
        )
            ? id
            : throw new UnauthorizedAccessException();

    protected async Task<IActionResult> ExecuteDomainAsync(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return Problem(
                title: "Not Found",
                detail: ex.Message,
                statusCode: StatusCodes.Status404NotFound
            );
        }
        catch (DomainValidationException ex)
        {
            return Problem(
                title: ex.Title,
                detail: ex.Message,
                statusCode: StatusCodes.Status400BadRequest
            );
        }
        catch (ConflictException ex)
        {
            return Problem(
                title: ex.Title,
                detail: ex.Message,
                statusCode: StatusCodes.Status409Conflict
            );
        }
    }
}
