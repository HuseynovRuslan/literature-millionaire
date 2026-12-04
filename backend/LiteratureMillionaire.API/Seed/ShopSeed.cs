using LiteratureMillionaire.API.Data;
using LiteratureMillionaire.API.Entities;
using Microsoft.EntityFrameworkCore;

namespace LiteratureMillionaire.API.Seed;

/// <summary>
/// Seeds the starter reward shop catalogue (T-shirts, pens, notebooks, tote bags) on first run.
/// Guarded by <c>AnyAsync()</c> so administrator edits or removals are never reverted on restart.
/// </summary>
public static class ShopSeed
{
    public static async Task SeedAsync(ApplicationDbContext db, CancellationToken ct = default)
    {
        if (await db.ShopProducts.AnyAsync(ct))
        {
            return;
        }

        var now = DateTime.UtcNow;
        db.ShopProducts.AddRange(
            new ShopProduct
            {
                Name = "Kitabxana 2.0 Maykası",
                Description = "100% pambıq, yumşaq toxumalı xüsusi buraxılış Kitabxana 2.0 maykası. Gündəlik istifadə və oxucu klubları üçün ideal seçim.",
                Category = "Geyim",
                PriceCoins = 120,
                StockQuantity = 30,
                RequiresSize = true,
                AvailableSizes = "S,M,L,XL",
                IsActive = true,
                DisplayOrder = 10,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            },
            new ShopProduct
            {
                Name = "Bilik Bağı Qələmi",
                Description = "Zərif qızılı detallı metal korpuslu qələm — qeydlər, oxu gündəliyi və ilham anları üçün.",
                Category = "Dəftərxana",
                PriceCoins = 40,
                StockQuantity = 100,
                RequiresSize = false,
                IsActive = true,
                DisplayOrder = 20,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            },
            new ShopProduct
            {
                Name = "Ədəbiyyat Oxu Bloknotu",
                Description = "Krem rəngli sıx kağızlı, sərt üzlüklü oxu gündəliyi. Sevdiyiniz sitatları və kitab qeydlərini toplayın.",
                Category = "Dəftərxana",
                PriceCoins = 75,
                StockQuantity = 50,
                RequiresSize = false,
                IsActive = true,
                DisplayOrder = 30,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            },
            new ShopProduct
            {
                Name = "Oxucu Parça Çantası (Tote Bag)",
                Description = "Möhkəm kətan parçadan hazırlanmış, bir neçə kitabı rahatlıqla daşıyan ekoloji kitab çantası.",
                Category = "Aksesuar",
                PriceCoins = 95,
                StockQuantity = 25,
                RequiresSize = false,
                IsActive = true,
                DisplayOrder = 40,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });

        await db.SaveChangesAsync(ct);
    }
}
