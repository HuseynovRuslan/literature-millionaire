using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LiteratureMillionaire.API.Controllers;

/// <summary>Admin CRUD for reward shop products and order fulfillment/cancellation.</summary>
[ApiController]
[Route("api/admin/shop")]
[Authorize(Policy = AdminAuth.Policy)]
[Produces("application/json")]
public class AdminShopController : ControllerBase
{
    private readonly IAdminShopService _shop;

    public AdminShopController(IAdminShopService shop) => _shop = shop;

    [HttpGet("products")]
    [ProducesResponseType(typeof(IReadOnlyList<AdminShopProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminShopProductDto>>> ListProducts(CancellationToken ct) =>
        Ok(await _shop.ListProductsAsync(ct));

    [HttpPost("products")]
    [ProducesResponseType(typeof(AdminShopProductDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AdminShopProductDto>> CreateProduct([FromBody] AdminShopProductInput input, CancellationToken ct)
    {
        try
        {
            var created = await _shop.CreateProductAsync(input, AdminAuth.Actor(User), ct);
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (AdminShopValidationException ex)
        {
            return ValidationError(ex.Errors);
        }
    }

    [HttpPut("products/{id:int}")]
    [ProducesResponseType(typeof(AdminShopProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminShopProductDto>> UpdateProduct(int id, [FromBody] AdminShopProductInput input, CancellationToken ct)
    {
        try
        {
            var updated = await _shop.UpdateProductAsync(id, input, AdminAuth.Actor(User), ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (AdminShopValidationException ex)
        {
            return ValidationError(ex.Errors);
        }
    }

    [HttpDelete("products/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteProduct(int id, CancellationToken ct)
    {
        var ok = await _shop.DeleteOrDeactivateProductAsync(id, AdminAuth.Actor(User), ct);
        return ok ? NoContent() : NotFound();
    }

    [HttpGet("orders")]
    [ProducesResponseType(typeof(IReadOnlyList<AdminShopOrderDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminShopOrderDto>>> ListOrders(
        [FromQuery] string? status, [FromQuery] string? q, CancellationToken ct) =>
        Ok(await _shop.ListOrdersAsync(status, q, ct));

    [HttpPost("orders/{id:int}/fulfill")]
    [ProducesResponseType(typeof(AdminShopOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminShopOrderDto>> FulfillOrder(int id, CancellationToken ct)
    {
        try
        {
            var order = await _shop.FulfillOrderAsync(id, AdminAuth.Actor(User), ct);
            return order is null ? NotFound() : Ok(order);
        }
        catch (ShopException ex)
        {
            return ShopProblem(ex);
        }
    }

    [HttpPost("orders/{id:int}/cancel")]
    [ProducesResponseType(typeof(AdminShopOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminShopOrderDto>> CancelOrder(int id, CancellationToken ct)
    {
        try
        {
            var order = await _shop.CancelOrderAsync(id, AdminAuth.Actor(User), ct);
            return order is null ? NotFound() : Ok(order);
        }
        catch (ShopException ex)
        {
            return ShopProblem(ex);
        }
    }

    private ActionResult ValidationError(IReadOnlyDictionary<string, string[]> errors)
    {
        var problem = new ValidationProblemDetails(errors.ToDictionary(e => e.Key, e => e.Value))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Məhsul məlumatlarını yoxlayın.",
        };
        return BadRequest(problem);
    }

    private ObjectResult ShopProblem(ShopException ex)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(
            HttpContext, statusCode: ex.StatusCode, title: "Sifariş əməliyyatı alınmadı", detail: ex.Message);
        problem.Extensions["code"] = ex.Code;
        return StatusCode(ex.StatusCode, problem);
    }
}
