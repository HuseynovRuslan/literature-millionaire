namespace LiteratureMillionaire.API.Entities;

/// <summary>
/// A player's coin redemption order for a <see cref="ShopProduct"/>. Carries a human-readable pickup code
/// (<see cref="OrderCode"/>) that staff verify when handing over the reward.
/// </summary>
public class ShopOrder
{
    public const string StatusPending = "pending";
    public const string StatusFulfilled = "fulfilled";
    public const string StatusCancelled = "cancelled";

    public const int OrderCodeMaxLength = 20;
    public const int SelectedSizeMaxLength = 16;
    public const int NoteMaxLength = 300;
    public const int MaxQuantityPerOrder = 10;

    public int Id { get; set; }

    /// <summary>Unique human-readable pickup voucher code, e.g. "KTB-7F4A92".</summary>
    public string OrderCode { get; set; } = string.Empty;

    public int ParticipantId { get; set; }
    public Participant Participant { get; set; } = null!;

    public int ProductId { get; set; }
    public ShopProduct Product { get; set; } = null!;

    /// <summary>Snapshot of the product name at purchase time so history stays accurate if renamed later.</summary>
    public string ProductNameSnapshot { get; set; } = string.Empty;

    public int Quantity { get; set; } = 1;
    public int UnitPriceCoins { get; set; }
    public int TotalCoins { get; set; }

    public string? SelectedSize { get; set; }
    public string? Note { get; set; }

    public string Status { get; set; } = StatusPending;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAtUtc { get; set; }
    public string? ResolvedByAdmin { get; set; }
}
