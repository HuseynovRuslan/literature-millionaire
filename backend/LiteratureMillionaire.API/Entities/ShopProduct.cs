namespace LiteratureMillionaire.API.Entities;

/// <summary>
/// A physical or digital reward item players can redeem with coins (e.g. T-shirts, pens, notebooks).
/// Fully manageable from the admin panel.
/// </summary>
public class ShopProduct
{
    public const int NameMaxLength = 160;
    public const int DescriptionMaxLength = 1000;
    public const int CategoryMaxLength = 60;
    public const int ImageUrlMaxLength = 500;
    public const int AvailableSizesMaxLength = 120;

    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Hədiyyə";

    /// <summary>Cost in coins per unit (strictly positive).</summary>
    public int PriceCoins { get; set; }

    /// <summary>Null means unlimited stock; >= 0 means tracked stock decremented atomically on purchase.</summary>
    public int? StockQuantity { get; set; }

    public string? ImageUrl { get; set; }

    /// <summary>When true, buyers must choose a size from <see cref="AvailableSizes"/> (e.g. T-shirts).</summary>
    public bool RequiresSize { get; set; }

    /// <summary>Comma-separated allowed sizes, e.g. "S,M,L,XL".</summary>
    public string? AvailableSizes { get; set; }

    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<ShopOrder> Orders { get; set; } = new List<ShopOrder>();

    public IReadOnlyList<string> ParseSizes()
    {
        if (string.IsNullOrWhiteSpace(AvailableSizes))
        {
            return Array.Empty<string>();
        }

        return AvailableSizes
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
