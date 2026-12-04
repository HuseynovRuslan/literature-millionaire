using System.Globalization;
using LiteratureMillionaire.API.Data;
using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Entities;
using Microsoft.EntityFrameworkCore;

namespace LiteratureMillionaire.API.Services;

public sealed class AdminShopValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("Məhsul məlumatları düzgün deyil.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

public interface IAdminShopService
{
    Task<IReadOnlyList<AdminShopProductDto>> ListProductsAsync(CancellationToken ct = default);
    Task<AdminShopProductDto> CreateProductAsync(AdminShopProductInput input, AdminActor actor, CancellationToken ct = default);
    Task<AdminShopProductDto?> UpdateProductAsync(int id, AdminShopProductInput input, AdminActor actor, CancellationToken ct = default);
    Task<bool> DeleteOrDeactivateProductAsync(int id, AdminActor actor, CancellationToken ct = default);
    Task<IReadOnlyList<AdminShopOrderDto>> ListOrdersAsync(string? status, string? search, CancellationToken ct = default);
    Task<AdminShopOrderDto?> FulfillOrderAsync(int orderId, AdminActor actor, CancellationToken ct = default);
    Task<AdminShopOrderDto?> CancelOrderAsync(int orderId, AdminActor actor, CancellationToken ct = default);
}

public sealed class AdminShopService : IAdminShopService
{
    private readonly ApplicationDbContext _db;
    private readonly IAdminAuditLog _audit;

    public AdminShopService(ApplicationDbContext db, IAdminAuditLog audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<IReadOnlyList<AdminShopProductDto>> ListProductsAsync(CancellationToken ct = default)
    {
        var products = await _db.ShopProducts
            .AsNoTracking()
            .OrderByDescending(p => p.IsActive)
            .ThenBy(p => p.DisplayOrder)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        var orderStats = await _db.ShopOrders
            .AsNoTracking()
            .GroupBy(o => o.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                Total = g.Count(),
                Pending = g.Count(o => o.Status == ShopOrder.StatusPending),
            })
            .ToDictionaryAsync(x => x.ProductId, ct);

        return products.Select(p =>
        {
            orderStats.TryGetValue(p.Id, out var stat);
            return ToAdminProductDto(p, stat?.Total ?? 0, stat?.Pending ?? 0);
        }).ToList();
    }

    public async Task<AdminShopProductDto> CreateProductAsync(AdminShopProductInput input, AdminActor actor, CancellationToken ct = default)
    {
        var normalized = ValidateAndNormalize(input);
        var now = DateTime.UtcNow;
        var product = new ShopProduct
        {
            Name = normalized.Name,
            Description = normalized.Description,
            Category = normalized.Category,
            PriceCoins = normalized.PriceCoins,
            StockQuantity = normalized.StockQuantity,
            ImageUrl = normalized.ImageUrl,
            RequiresSize = normalized.RequiresSize,
            AvailableSizes = normalized.AvailableSizes,
            IsActive = normalized.IsActive,
            DisplayOrder = normalized.DisplayOrder,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        _db.ShopProducts.Add(product);
        await _db.SaveChangesAsync(ct);
        await _audit.RecordAsync(actor, "shop-product-created", "shop-product",
            product.Id.ToString(CultureInfo.InvariantCulture),
            $"{product.Name} · {product.PriceCoins} koin · {(product.StockQuantity is null ? "limitsiz" : $"{product.StockQuantity} ədəd")}", ct);
        await tx.CommitAsync(ct);

        return ToAdminProductDto(product, totalOrders: 0, pendingOrders: 0);
    }

    public async Task<AdminShopProductDto?> UpdateProductAsync(int id, AdminShopProductInput input, AdminActor actor, CancellationToken ct = default)
    {
        var product = await _db.ShopProducts.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return null;
        }

        var normalized = ValidateAndNormalize(input);
        product.Name = normalized.Name;
        product.Description = normalized.Description;
        product.Category = normalized.Category;
        product.PriceCoins = normalized.PriceCoins;
        product.StockQuantity = normalized.StockQuantity;
        product.ImageUrl = normalized.ImageUrl;
        product.RequiresSize = normalized.RequiresSize;
        product.AvailableSizes = normalized.AvailableSizes;
        product.IsActive = normalized.IsActive;
        product.DisplayOrder = normalized.DisplayOrder;
        product.UpdatedAtUtc = DateTime.UtcNow;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.SaveChangesAsync(ct);
        await _audit.RecordAsync(actor, "shop-product-updated", "shop-product",
            product.Id.ToString(CultureInfo.InvariantCulture),
            $"{product.Name} · {product.PriceCoins} koin · {(product.IsActive ? "aktiv" : "deaktiv")}", ct);
        await tx.CommitAsync(ct);

        var totalOrders = await _db.ShopOrders.CountAsync(o => o.ProductId == id, ct);
        var pendingOrders = await _db.ShopOrders.CountAsync(o => o.ProductId == id && o.Status == ShopOrder.StatusPending, ct);
        return ToAdminProductDto(product, totalOrders, pendingOrders);
    }

    public async Task<bool> DeleteOrDeactivateProductAsync(int id, AdminActor actor, CancellationToken ct = default)
    {
        var product = await _db.ShopProducts.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return false;
        }

        var hasOrders = await _db.ShopOrders.AnyAsync(o => o.ProductId == id, ct);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        if (hasOrders)
        {
            product.IsActive = false;
            product.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            await _audit.RecordAsync(actor, "shop-product-deactivated", "shop-product",
                id.ToString(CultureInfo.InvariantCulture), $"{product.Name} (sifariş tarixçəsi olduğu üçün arxivləndi)", ct);
        }
        else
        {
            _db.ShopProducts.Remove(product);
            await _db.SaveChangesAsync(ct);
            await _audit.RecordAsync(actor, "shop-product-deleted", "shop-product",
                id.ToString(CultureInfo.InvariantCulture), product.Name, ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<AdminShopOrderDto>> ListOrdersAsync(string? status, string? search, CancellationToken ct = default)
    {
        var query = _db.ShopOrders
            .AsNoTracking()
            .Include(o => o.Participant)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim().ToLowerInvariant();
            if (s is ShopOrder.StatusPending or ShopOrder.StatusFulfilled or ShopOrder.StatusCancelled)
            {
                query = query.Where(o => o.Status == s);
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(o =>
                o.OrderCode.ToLower().Contains(term)
                || o.ProductNameSnapshot.ToLower().Contains(term)
                || o.Participant.FullName.ToLower().Contains(term));
        }

        var orders = await query
            .OrderBy(o => o.Status == ShopOrder.StatusPending ? 0 : o.Status == ShopOrder.StatusFulfilled ? 1 : 2)
            .ThenByDescending(o => o.Id)
            .Take(200)
            .ToListAsync(ct);

        return orders.Select(ToAdminOrderDto).ToList();
    }

    public async Task<AdminShopOrderDto?> FulfillOrderAsync(int orderId, AdminActor actor, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var order = await _db.ShopOrders.Include(o => o.Participant).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return null;
        }

        if (order.Status != ShopOrder.StatusPending)
        {
            throw new ShopException(StatusCodes.Status409Conflict, "ORDER_ALREADY_RESOLVED",
                "Bu sifariş artıq tamamlanıb və ya ləğv edilib.");
        }

        var now = DateTime.UtcNow;
        var updated = await _db.ShopOrders
            .Where(o => o.Id == orderId && o.Status == ShopOrder.StatusPending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(o => o.Status, ShopOrder.StatusFulfilled)
                .SetProperty(o => o.ResolvedAtUtc, now)
                .SetProperty(o => o.ResolvedByAdmin, actor.FullName), ct);

        if (updated != 1)
        {
            await tx.RollbackAsync(ct);
            throw new ShopException(StatusCodes.Status409Conflict, "ORDER_ALREADY_RESOLVED",
                "Bu sifariş artıq dəyişdirilib.");
        }

        await _audit.RecordAsync(actor, "shop-order-fulfilled", "shop-order",
            orderId.ToString(CultureInfo.InvariantCulture),
            $"{order.OrderCode} · {order.ProductNameSnapshot} ×{order.Quantity} ({order.TotalCoins} koin)", ct);
        await tx.CommitAsync(ct);

        order.Status = ShopOrder.StatusFulfilled;
        order.ResolvedAtUtc = now;
        order.ResolvedByAdmin = actor.FullName;
        return ToAdminOrderDto(order);
    }

    public async Task<AdminShopOrderDto?> CancelOrderAsync(int orderId, AdminActor actor, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var order = await _db.ShopOrders
            .Include(o => o.Participant)
            .Include(o => o.Product)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return null;
        }

        if (order.Status != ShopOrder.StatusPending)
        {
            throw new ShopException(StatusCodes.Status409Conflict, "ORDER_ALREADY_RESOLVED",
                "Yalnız gözləyən sifarişlər ləğv edilə bilər.");
        }

        var now = DateTime.UtcNow;
        var updated = await _db.ShopOrders
            .Where(o => o.Id == orderId && o.Status == ShopOrder.StatusPending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(o => o.Status, ShopOrder.StatusCancelled)
                .SetProperty(o => o.ResolvedAtUtc, now)
                .SetProperty(o => o.ResolvedByAdmin, actor.FullName), ct);

        if (updated != 1)
        {
            await tx.RollbackAsync(ct);
            throw new ShopException(StatusCodes.Status409Conflict, "ORDER_ALREADY_RESOLVED",
                "Bu sifariş artıq dəyişdirilib.");
        }

        // Refund coins to participant
        await _db.Participants
            .Where(p => p.Id == order.ParticipantId)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.CoinBalance, p => p.CoinBalance + order.TotalCoins), ct);

        var balanceAfter = await _db.Participants
            .AsNoTracking()
            .Where(p => p.Id == order.ParticipantId)
            .Select(p => p.CoinBalance)
            .FirstAsync(ct);

        // Restore stock if tracked
        if (order.Product.StockQuantity is not null)
        {
            await _db.ShopProducts
                .Where(p => p.Id == order.ProductId && p.StockQuantity != null)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(p => p.StockQuantity, p => p.StockQuantity + order.Quantity)
                    .SetProperty(p => p.UpdatedAtUtc, now), ct);
        }

        _db.CoinTransactions.Add(new CoinTransaction
        {
            ParticipantId = order.ParticipantId,
            Amount = order.TotalCoins,
            BalanceAfter = balanceAfter,
            Kind = CoinTransaction.KindOrderRefund,
            ReferenceType = CoinTransaction.RefOrder,
            ReferenceId = order.Id,
            Description = $"Ləğv edilən sifarişin geri qaytarılması ({order.OrderCode})",
            CreatedAtUtc = now,
        });
        await _db.SaveChangesAsync(ct);

        await _audit.RecordAsync(actor, "shop-order-cancelled", "shop-order",
            orderId.ToString(CultureInfo.InvariantCulture),
            $"{order.OrderCode} · {order.TotalCoins} koin geri qaytarıldı", ct);
        await tx.CommitAsync(ct);

        order.Status = ShopOrder.StatusCancelled;
        order.ResolvedAtUtc = now;
        order.ResolvedByAdmin = actor.FullName;
        return ToAdminOrderDto(order);
    }

    private sealed record NormalizedProduct(
        string Name,
        string Description,
        string Category,
        int PriceCoins,
        int? StockQuantity,
        string? ImageUrl,
        bool RequiresSize,
        string? AvailableSizes,
        bool IsActive,
        int DisplayOrder);

    private static NormalizedProduct ValidateAndNormalize(AdminShopProductInput input)
    {
        var errors = new Dictionary<string, List<string>>();
        static void Add(Dictionary<string, List<string>> map, string key, string msg)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(msg);
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length < 2) Add(errors, "name", "Məhsulun adını yazın.");
        else if (name.Length > ShopProduct.NameMaxLength) Add(errors, "name", $"Ad ən çox {ShopProduct.NameMaxLength} simvol ola bilər.");

        var description = input.Description?.Trim() ?? string.Empty;
        if (description.Length > ShopProduct.DescriptionMaxLength)
            Add(errors, "description", $"Təsvir ən çox {ShopProduct.DescriptionMaxLength} simvol ola bilər.");

        var category = string.IsNullOrWhiteSpace(input.Category) ? "Hədiyyə" : input.Category.Trim();
        if (category.Length > ShopProduct.CategoryMaxLength)
            Add(errors, "category", $"Kateqoriya ən çox {ShopProduct.CategoryMaxLength} simvol ola bilər.");

        if (input.PriceCoins <= 0 || input.PriceCoins > 100_000)
            Add(errors, "priceCoins", "Qiymət 1 ilə 100 000 koin arasında olmalıdır.");

        if (input.StockQuantity is < 0 or > 100_000)
            Add(errors, "stockQuantity", "Stok sayı 0 və ya daha böyük olmalıdır.");

        var imageUrl = string.IsNullOrWhiteSpace(input.ImageUrl) ? null : input.ImageUrl.Trim();
        if (!LocalImagePath.IsProductImage(imageUrl))
            Add(errors, "imageUrl", "Yalnız paneldən yüklənmiş məhsul şəkli seçilə bilər.");

        string? normalizedSizes = null;
        if (input.RequiresSize)
        {
            var sizes = (input.AvailableSizes ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => s.Length > 0 && s.Length <= ShopOrder.SelectedSizeMaxLength)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (sizes.Length == 0)
            {
                Add(errors, "availableSizes", "Ölçü seçimi aktivdirsə, ən azı bir ölçü yazın (məs: S, M, L, XL).");
            }
            else
            {
                normalizedSizes = string.Join(",", sizes);
                if (normalizedSizes.Length > ShopProduct.AvailableSizesMaxLength)
                {
                    Add(errors, "availableSizes", "Ölçü siyahısı çox uzundur.");
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new AdminShopValidationException(errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }

        return new NormalizedProduct(
            name,
            description,
            category,
            input.PriceCoins,
            input.StockQuantity,
            imageUrl,
            input.RequiresSize,
            normalizedSizes,
            input.IsActive,
            input.DisplayOrder);
    }

    private static AdminShopProductDto ToAdminProductDto(ShopProduct p, int totalOrders, int pendingOrders) => new(
        p.Id,
        p.Name,
        p.Description,
        p.Category,
        p.PriceCoins,
        p.StockQuantity,
        p.ImageUrl,
        p.RequiresSize,
        p.ParseSizes(),
        p.IsActive,
        p.DisplayOrder,
        totalOrders,
        pendingOrders,
        p.CreatedAtUtc,
        p.UpdatedAtUtc);

    private static AdminShopOrderDto ToAdminOrderDto(ShopOrder o) => new(
        o.Id,
        o.OrderCode,
        o.ParticipantId,
        o.Participant.FullName,
        o.Participant.NormalizedPhoneNumber ?? o.Participant.Email ?? string.Empty,
        o.ProductId,
        o.ProductNameSnapshot,
        o.Quantity,
        o.UnitPriceCoins,
        o.TotalCoins,
        o.SelectedSize,
        o.Note,
        o.Status,
        o.CreatedAtUtc,
        o.ResolvedAtUtc,
        o.ResolvedByAdmin);
}
