namespace LiteratureMillionaire.API.Dtos;

public sealed record CoinTransactionDto(
    int Id,
    int Amount,
    int BalanceAfter,
    string Kind,
    string Description,
    DateTime CreatedAtUtc);

public sealed record WalletSummaryDto(
    int ParticipantId,
    string FullName,
    int CoinBalance,
    IReadOnlyList<CoinTransactionDto> RecentTransactions);

public sealed record ShopProductDto(
    int Id,
    string Name,
    string Description,
    string Category,
    int PriceCoins,
    int? StockQuantity,
    bool InStock,
    string? ImageUrl,
    bool RequiresSize,
    IReadOnlyList<string> AvailableSizes,
    int DisplayOrder);

public sealed class CreateShopOrderRequestDto
{
    public int ProductId { get; set; }
    public int Quantity { get; set; } = 1;
    public string? SelectedSize { get; set; }
    public string? Note { get; set; }
}

public sealed record ShopOrderDto(
    int Id,
    string OrderCode,
    int ProductId,
    string ProductName,
    string? ProductImageUrl,
    int Quantity,
    int UnitPriceCoins,
    int TotalCoins,
    string? SelectedSize,
    string? Note,
    string Status,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc);

public sealed record CreateShopOrderResponseDto(
    ShopOrderDto Order,
    int CoinBalance);

// --- Admin Shop DTOs ---

public sealed record AdminShopProductDto(
    int Id,
    string Name,
    string Description,
    string Category,
    int PriceCoins,
    int? StockQuantity,
    string? ImageUrl,
    bool RequiresSize,
    IReadOnlyList<string> AvailableSizes,
    bool IsActive,
    int DisplayOrder,
    int TotalOrders,
    int PendingOrders,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed class AdminShopProductInput
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public int PriceCoins { get; set; }
    public int? StockQuantity { get; set; }
    public string? ImageUrl { get; set; }
    public bool RequiresSize { get; set; }
    public string? AvailableSizes { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
}

public sealed record AdminShopOrderDto(
    int Id,
    string OrderCode,
    int ParticipantId,
    string ParticipantName,
    string ParticipantContact,
    int ProductId,
    string ProductName,
    int Quantity,
    int UnitPriceCoins,
    int TotalCoins,
    string? SelectedSize,
    string? Note,
    string Status,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    string? ResolvedByAdmin);
