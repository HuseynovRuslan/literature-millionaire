using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiteratureMillionaire.API.Controllers;

[ApiController]
[Route("api/wallet")]
[Produces("application/json")]
public class WalletController : ControllerBase
{
    private readonly IPlayerSessionService _sessions;
    private readonly IWalletService _wallet;

    public WalletController(IPlayerSessionService sessions, IWalletService wallet)
    {
        _sessions = sessions;
        _wallet = wallet;
    }

    /// <summary>Returns the signed-in player's coin balance and recent coin ledger entries.</summary>
    [HttpGet("me")]
    [ProducesResponseType(typeof(WalletSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<WalletSummaryDto>> Me(CancellationToken ct)
    {
        var participant = await _sessions.ResolveParticipantAsync(Request, ct);
        if (participant is null)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, StatusCodes.Status401Unauthorized, "Sign-in required",
                "Balansı görmək üçün daxil olun.");
            problem.Extensions["code"] = "PLAYER_AUTH_REQUIRED";
            return Unauthorized(problem);
        }

        return Ok(await _wallet.GetWalletAsync(participant.Id, ct));
    }
}
