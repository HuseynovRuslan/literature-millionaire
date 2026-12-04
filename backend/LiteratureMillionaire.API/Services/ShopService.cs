using System.Security.Cryptography;
using LiteratureMillionaire.API.Data;
using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Entities;
using Microsoft.EntityFrameworkCore;

namespace LiteratureMillionaire.API.Services;

public sealed class ShopException(int statusCode, string code, string message, IReadOnlyDictionary<string, object?>? extensions = null)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public IReadOnlyDictionary<string, object?>? Extensions { get; } = extensions;
}

public interface IShopService
{
    Task<IReadOnlyList<ShopProductDto>> ListActiveProductsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ShopOrderDto>> ListMyOrdersAsync(int participantId, CancellationToken ct = default);
    Task<CreateShopOrderResponseDto> PurchaseAsync(int participantId, CreateShopOrderRequestDto request, CancellationToken ct = default);
}

public sealed class ShopService : IShopService
{
    private const string CodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    private readonly ApplicationDbContext _db;

    public ShopService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<ShopProductDto>> ListActiveProductsAsync(CancellationToken ct = default)
    {
        var products = await _db.ShopProducts
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        return products.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<ShopOrderDto>> ListMyOrdersAsync(int participantId, CancellationToken ct = default)
    {
        return await _db.ShopOrders
            .AsNoTracking()
            .Where(o => o.ParticipantId == participantId)
            .OrderByDescending(o => o.Id)
            .Select(o => new ShopOrderDto(
                o.Id,
                o.OrderCode,
                o.ProductId,
                o.ProductNameSnapshot,
                o.Product.ImageUrl,
                o.Quantity,
                o.UnitPriceCoins,
                o.TotalCoins,
                o.SelectedSize,
                o.Note,
                o.Status,
                o.CreatedAtUtc,
                o.ResolvedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<CreateShopOrderResponseDto> PurchaseAsync(int participantId, CreateShopOrderRequestDto request, CancellationToken ct = default)
    {
        if (request.Quantity is < 1 or > ShopOrder.MaxQuantityPerOrder)
        {
            throw new ShopException(StatusCodes.Status400BadRequest, "INVALID_QUANTITY",
                $"Miqdar 1 ilə {ShopOrder.MaxQuantityPerOrder} arasında olmalıdır.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is not null && note.Length > ShopOrder.NoteMaxLength)
        {
            throw new ShopException(StatusCodes.Status400BadRequest, "NOTE_TOO_LONG",
                $"Qeyd ən çox {ShopOrder.NoteMaxLength} simvol ola bilər.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var product = await _db.ShopProducts
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.ProductId && p.IsActive, ct);
        if (product is null)
        {
            throw new ShopException(StatusCodes.Status404NotFound, "PRODUCT_NOT_FOUND",
                "Məhsul tapılmadı və ya artıq satışda deyil.");
        }

        string? selectedSize = null;
        if (product.RequiresSize)
        {
            var sizes = product.ParseSizes();
            var requested = request.SelectedSize?.Trim() ?? string.Empty;
            var matched = sizes.FirstOrDefault(s => string.Equals(s, requested, StringComparison.OrdinalIgnoreCase));
            if (matched is null)
            {
                throw new ShopException(StatusCodes.Status400BadRequest, "SIZE_REQUIRED",
                    sizes.Count > 0
                        ? $"Ölçü seçin ({string.Join(", ", sizes)})."
                        : "Bu məhsul üçün ölçü seçilməlidir.");
            }
            selectedSize = matched;
        }

        var totalCoins = checked(product.PriceCoins * request.Quantity);

        if (product.StockQuantity is not null)
        {
            var stockUpdated = await _db.ShopProducts
                .Where(p => p.Id == product.Id && p.IsActive && p.StockQuantity >= request.Quantity)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(p => p.StockQuantity, p => p.StockQuantity - request.Quantity)
                    .SetProperty(p => p.UpdatedAtUtc, DateTime.UtcNow), ct);

            if (stockUpdated != 1)
            {
                await transaction.RollbackAsync(ct);
                throw new ShopException(StatusCodes.Status409Conflict, "OUT_OF_STOCK",
                    "Bu məhsuldan anbarda kifayət qədər qalmayıb.");
            }
        }

        var debited = await _db.Participants
            .Where(p => p.Id == participantId && p.CoinBalance >= totalCoins)
            .ExecuteUpdateAsync(set => set
                .SetProperty(p => p.CoinBalance, p => p.CoinBalance - totalCoins), ct);

        if (debited != 1)
        {
            var currentBalance = await _db.Participants
                .AsNoTracking()
                .Where(p => p.Id == participantId)
                .Select(p => p.CoinBalance)
                .FirstOrDefaultAsync(ct);

            await transaction.RollbackAsync(ct);
            throw new ShopException(StatusCodes.Status409Conflict, "INSUFFICIENT_COINS",
                $"Kifayət qədər koininiz yoxdur. Tələb olunur: {totalCoins} koin, balansınız: {currentBalance} koin.",
                new Dictionary<string, object?>
                {
                    ["requiredCoins"] = totalCoins,
                    ["currentBalance"] = currentBalance,
                });
        }

        var balanceAfter = await _db.Participants
            .AsNoTracking()
            .Where(p => p.Id == participantId)
            .Select(p => p.CoinBalance)
            .FirstAsync(ct);

        var now = DateTime.UtcNow;
        var order = new ShopOrder
        {
            OrderCode = await GenerateUniqueOrderCodeAsync(ct),
            ParticipantId = participantId,
            ProductId = product.Id,
            ProductNameSnapshot = product.Name,
            Quantity = request.Quantity,
            UnitPriceCoins = product.PriceCoins,
            TotalCoins = totalCoins,
            SelectedSize = selectedSize,
            Note = note,
            Status = ShopOrder.StatusPending,
            CreatedAtUtc = now,
        };
        _db.ShopOrders.Add(order);
        await _db.SaveChangesAsync(ct);

        var desc = request.Quantity > 1
            ? $"{product.Name} ×{request.Quantity} ({order.OrderCode})"
            : $"{product.Name} ({order.OrderCode})";

        _db.CoinTransactions.Add(new CoinTransaction
        {
            ParticipantId = participantId,
            Amount = -totalCoins,
            BalanceAfter = balanceAfter,
            Kind = CoinTransaction.KindShopPurchase,
            ReferenceType = CoinTransaction.RefOrder,
            ReferenceId = order.Id,
            Description = desc.Length <= 300 ? desc : desc[..300],
            CreatedAtUtc = now,
        });
        await _db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);

        var dto = new ShopOrderDto(
            order.Id,
            order.OrderCode,
            order.ProductId,
            order.ProductNameSnapshot,
            product.ImageUrl,
            order.Quantity,
            order.UnitPriceCoins,
            order.TotalCoins,
            order.SelectedSize,
            order.Note,
            order.Status,
            order.CreatedAtUtc,
            order.ResolvedAtUtc);

        return new CreateShopOrderResponseDto(dto, balanceAfter);
    }

    private async Task<string> GenerateUniqueOrderCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var chars = new char[6];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            }
            var code = $"KTB-{new string(chars)}";
            if (!await _db.ShopOrders.AnyAsync(o => o.OrderCode == code, ct))
            {
                return code;
            }
        }

        return $"KTB-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
    }

    private static ShopProductDto ToDto(ShopProduct p) => new(
        p.Id,
        p.Name,
        p.Description,
        p.Category,
        p.PriceCoins,
        p.StockQuantity,
        InStock: p.StockQuantity is null or > 0,
        p.ImageUrl,
        p.RequiresSize,
        p.ParseSizes(),
        p.DisplayOrder);
}
