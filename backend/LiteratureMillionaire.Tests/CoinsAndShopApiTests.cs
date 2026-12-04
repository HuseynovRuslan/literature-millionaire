using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LiteratureMillionaire.API.Data;
using LiteratureMillionaire.API.Entities;
using LiteratureMillionaire.API.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace LiteratureMillionaire.Tests;

public class CoinsAndShopApiTests
{
    [Fact]
    public async Task Passing_quiz_awards_configured_coins_and_allows_purchasing_shop_item_with_size()
    {
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();
        var campaignId = await factory.SeedPlayableCampaignAsync(includeQuestions: true);

        // Configure explicit coin formula on the campaign and seed a T-shirt product.
        int tshirtId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var campaign = await db.MonthlyCampaigns.FirstAsync(c => c.Id == campaignId);
            campaign.RewardCoins = 80;
            campaign.CoinsPerPoint = 2;

            var tshirt = new ShopProduct
            {
                Name = "Test Mayka",
                Description = "Pambıq mayka",
                Category = "Geyim",
                PriceCoins = 100,
                StockQuantity = 2,
                RequiresSize = true,
                AvailableSizes = "S,M,L",
                IsActive = true,
                DisplayOrder = 1,
            };
            db.ShopProducts.Add(tshirt);
            await db.SaveChangesAsync();
            tshirtId = tshirt.Id;
        }

        // Play all 10 questions correctly using the in-memory session's known answers.
        const string phone = "+994507771122";
        using var startRes = await client.PostAsJsonAsync("/api/game/start",
            new { fullName = "Rəşad Əliyev", phoneNumber = phone, campaignId });
        Assert.Equal(HttpStatusCode.OK, startRes.StatusCode);
        var start = await startRes.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = start.GetProperty("sessionId").GetGuid();
        var questionId = start.GetProperty("question").GetProperty("id").GetInt32();

        GameSession session;
        using (var scope = factory.Services.CreateScope())
        {
            var cache = scope.ServiceProvider.GetRequiredService<IMemoryCache>();
            session = cache.Get<GameSession>(GameSession.CacheKey(sessionId))!;
        }

        JsonElement finalResult = default;
        for (var i = 0; i < 10; i++)
        {
            var correctLetter = session.Questions[i].CorrectDisplayOption.ToString();
            using var ansRes = await client.PostAsJsonAsync(
                $"/api/game/{sessionId}/answer",
                new { questionId, selectedOption = correctLetter });
            Assert.Equal(HttpStatusCode.OK, ansRes.StatusCode);
            var ans = await ansRes.Content.ReadFromJsonAsync<JsonElement>();
            if (i < 9)
            {
                questionId = ans.GetProperty("nextQuestion").GetProperty("id").GetInt32();
            }
            else
            {
                finalResult = ans.GetProperty("result").Clone();
            }
        }

        // 10/10 correct => 20 points => 80 + 20 * 2 = 120 coins awarded!
        Assert.True(finalResult.GetProperty("passed").GetBoolean());
        Assert.Equal(20, finalResult.GetProperty("pointsEarned").GetInt32());
        Assert.Equal(120, finalResult.GetProperty("coinsAwarded").GetInt32());
        Assert.Equal(120, finalResult.GetProperty("coinBalance").GetInt32());

        // Exchange dev identity for a persistent player session token.
        using var sessRes = await client.PostAsJsonAsync("/api/player/session",
            new { fullName = "Rəşad Əliyev", phoneNumber = phone });
        Assert.Equal(HttpStatusCode.OK, sessRes.StatusCode);
        var playerSession = await sessRes.Content.ReadFromJsonAsync<JsonElement>();
        var token = playerSession.GetProperty("playerToken").GetString()!;
        Assert.Equal(120, playerSession.GetProperty("coinBalance").GetInt32());

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Wallet reflects balance and quiz_reward transaction.
        using var walletRes = await client.GetAsync("/api/wallet/me");
        Assert.Equal(HttpStatusCode.OK, walletRes.StatusCode);
        var wallet = await walletRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(120, wallet.GetProperty("coinBalance").GetInt32());
        Assert.Single(wallet.GetProperty("recentTransactions").EnumerateArray());

        // Missing size on a T-shirt is refused with 400 SIZE_REQUIRED.
        using var missingSize = await client.PostAsJsonAsync("/api/shop/orders",
            new { productId = tshirtId, quantity = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, missingSize.StatusCode);
        var missingSizeBody = await missingSize.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SIZE_REQUIRED", missingSizeBody.GetProperty("code").GetString());

        // Valid purchase deducts 100 coins -> 20 remaining, generates KTB-... pickup code.
        using var buyRes = await client.PostAsJsonAsync("/api/shop/orders",
            new { productId = tshirtId, quantity = 1, selectedSize = "M", note = "Qara rəng" });
        Assert.Equal(HttpStatusCode.Created, buyRes.StatusCode);
        var bought = await buyRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20, bought.GetProperty("coinBalance").GetInt32());
        var orderCode = bought.GetProperty("order").GetProperty("orderCode").GetString()!;
        Assert.StartsWith("KTB-", orderCode);
        Assert.Equal("M", bought.GetProperty("order").GetProperty("selectedSize").GetString());

        // Second purchase fails with 409 INSUFFICIENT_COINS (only 20 coins left).
        using var secondBuy = await client.PostAsJsonAsync("/api/shop/orders",
            new { productId = tshirtId, quantity = 1, selectedSize = "L" });
        Assert.Equal(HttpStatusCode.Conflict, secondBuy.StatusCode);
        var secondBody = await secondBuy.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("INSUFFICIENT_COINS", secondBody.GetProperty("code").GetString());

        // Revoking session immediately blocks further wallet calls.
        using var revoke = await client.DeleteAsync("/api/player/session");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        using var afterRevoke = await client.GetAsync("/api/wallet/me");
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
    }

    [Fact]
    public async Task Admin_can_manage_products_and_cancel_order_with_coin_and_stock_refund()
    {
        await using var factory = AdminTestClient.NewFactory();
        using var admin = await AdminTestClient.SignedInAsync(factory);

        // Create a pen product via admin API.
        using var createRes = await AdminTestClient.SendAsync(admin, HttpMethod.Post, "/api/admin/shop/products", new
        {
            name = "Qızılı Qələm",
            description = "Kitabxana 2.0 kolleksiyası",
            category = "Dəftərxana",
            priceCoins = 40,
            stockQuantity = 5,
            requiresSize = false,
            isActive = true,
            displayOrder = 1,
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var createdProduct = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        var productId = createdProduct.GetProperty("id").GetInt32();

        // Give a participant 100 coins directly and place an order as that participant.
        int orderId;
        int participantId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var p = new Participant
            {
                FullName = "Nigar Həsənova",
                NormalizedPhoneNumber = "+994509998877",
                CoinBalance = 100,
                CreatedAtUtc = DateTime.UtcNow,
            };
            db.Participants.Add(p);
            await db.SaveChangesAsync();
            participantId = p.Id;

            var shop = scope.ServiceProvider.GetRequiredService<IShopService>();
            var placed = await shop.PurchaseAsync(participantId, new LiteratureMillionaire.API.Dtos.CreateShopOrderRequestDto
            {
                ProductId = productId,
                Quantity = 2,
            });
            orderId = placed.Order.Id;
            Assert.Equal(20, placed.CoinBalance);
        }

        // Admin cancels the pending order -> refunds 80 coins (back to 100) and restores stock (back to 5).
        using var cancelRes = await AdminTestClient.SendAsync(admin, HttpMethod.Post, $"/api/admin/shop/orders/{orderId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);
        var cancelled = await cancelRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("cancelled", cancelled.GetProperty("status").GetString());

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var balance = await db.Participants.Where(p => p.Id == participantId).Select(p => p.CoinBalance).FirstAsync();
            var stock = await db.ShopProducts.Where(p => p.Id == productId).Select(p => p.StockQuantity).FirstAsync();
            Assert.Equal(100, balance);
            Assert.Equal(5, stock);
        }
    }

    [Fact]
    public async Task Active_books_catalog_returns_active_books_only()
    {
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Books.AddRange(
                new Book { Title = "Ölülər", Author = "Cəlil Məmmədquluzadə", Description = "Tragikomediya", CoverImageUrl = "/covers/oluler.webp", IsActive = true },
                new Book { Title = "Gizli Kitab", Author = "Müəllif", Description = "Passiv", CoverImageUrl = "", IsActive = false });
            await db.SaveChangesAsync();
        }

        using var res = await client.GetAsync("/api/books/active");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var books = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(books.EnumerateArray(), b => b.GetProperty("title").GetString() == "Ölülər");
        Assert.DoesNotContain(books.EnumerateArray(), b => b.GetProperty("title").GetString() == "Gizli Kitab");
    }
}
