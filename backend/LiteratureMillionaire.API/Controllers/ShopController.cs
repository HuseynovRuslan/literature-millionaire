using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiteratureMillionaire.API.Controllers;

[ApiController]
[Route("api/shop")]
[Produces("application/json")]
public class ShopController : ControllerBase
{
    private readonly IShopService _shop;
    private readonly IPlayerSessionService _sessions;

    public ShopController(IShopService shop, IPlayerSessionService sessions)
    {
        _shop = shop;
        _sessions = sessions;
    }

    /// <summary>Lists all active reward products available for coin redemption.</summary>
    [HttpGet("products")]
    [ProducesResponseType(typeof(IReadOnlyList<ShopProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ShopProductDto>>> Products(CancellationToken ct) =>
        Ok(await _shop.ListActiveProductsAsync(ct));

    /// <summary>Lists the signed-in player's own shop orders and pickup codes.</summary>
    [HttpGet("orders/me")]
    [ProducesResponseType(typeof(IReadOnlyList<ShopOrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<ShopOrderDto>>> MyOrders(CancellationToken ct)
    {
        var participant = await _sessions.ResolveParticipantAsync(Request, ct);
        if (participant is null)
        {
            return UnauthorizedPlayer();
        }

        return Ok(await _shop.ListMyOrdersAsync(participant.Id, ct));
    }

    /// <summary>Redeems a reward product using the signed-in player's coin balance.</summary>
    [HttpPost("orders")]
    [ProducesResponseType(typeof(CreateShopOrderResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CreateShopOrderResponseDto>> CreateOrder(
        [FromBody] CreateShopOrderRequestDto request, CancellationToken ct)
    {
        var participant = await _sessions.ResolveParticipantAsync(Request, ct);
        if (participant is null)
        {
            return UnauthorizedPlayer();
        }

        try
        {
            var created = await _shop.PurchaseAsync(participant.Id, request, ct);
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (ShopException ex)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, statusCode: ex.StatusCode, title: "Shop order error", detail: ex.Message);
            problem.Extensions["code"] = ex.Code;
            if (ex.Extensions is not null)
            {
                foreach (var (key, value) in ex.Extensions)
                {
                    problem.Extensions[key] = value;
                }
            }
            return StatusCode(ex.StatusCode, problem);
        }
    }

    private ObjectResult UnauthorizedPlayer()
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(
            HttpContext, StatusCodes.Status401Unauthorized, "Sign-in required",
            "Mağazada sifariş vermək üçün daxil olun.");
        problem.Extensions["code"] = "PLAYER_AUTH_REQUIRED";
        return Unauthorized(problem);
    }
}
