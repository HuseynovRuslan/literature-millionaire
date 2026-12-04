using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiteratureMillionaire.API.Controllers;

/// <summary>Exchanges a short-lived QRLog/email sign-in ticket for a persistent player session token used by Wallet and Shop.</summary>
[ApiController]
[Route("api/player/session")]
[Produces("application/json")]
public class PlayerSessionController : ControllerBase
{
    private readonly IPlayerSessionService _sessions;

    public PlayerSessionController(IPlayerSessionService sessions) => _sessions = sessions;

    [HttpPost]
    [ProducesResponseType(typeof(PlayerSessionResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PlayerSessionResponseDto>> Create(
        [FromBody] CreatePlayerSessionRequestDto request, CancellationToken ct)
    {
        try
        {
            return Ok(await _sessions.CreateAsync(request, ct));
        }
        catch (PlayerSessionException ex)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, statusCode: ex.StatusCode, title: "Player session error", detail: ex.Message);
            problem.Extensions["code"] = ex.Code;
            return StatusCode(ex.StatusCode, problem);
        }
    }

    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        var bearer = PlayerSessionService.ExtractBearer(Request);
        if (!string.IsNullOrEmpty(bearer))
        {
            await _sessions.RevokeAsync(bearer, ct);
        }

        return NoContent();
    }
}
