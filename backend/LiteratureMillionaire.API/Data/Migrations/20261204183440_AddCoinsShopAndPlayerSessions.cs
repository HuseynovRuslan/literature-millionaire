using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LiteratureMillionaire.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCoinsShopAndPlayerSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_UploadedImages_Kind",
                table: "UploadedImages");

            migrationBuilder.AddColumn<int>(
                name: "CoinsAwarded",
                table: "QuizAttempts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CoinBalance",
                table: "Participants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CoinsPerPoint",
                table: "MonthlyCampaigns",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "RewardCoins",
                table: "MonthlyCampaigns",
                type: "integer",
                nullable: false,
                defaultValue: 50);

            migrationBuilder.CreateTable(
                name: "CoinTransactions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ParticipantId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<int>(type: "integer", nullable: false),
                    BalanceAfter = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", unicode: false, maxLength: 32, nullable: false),
                    ReferenceType = table.Column<string>(type: "character varying(32)", unicode: false, maxLength: 32, nullable: true),
                    ReferenceId = table.Column<int>(type: "integer", nullable: true),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoinTransactions", x => x.Id);
                    table.CheckConstraint("CK_CoinTransactions_BalanceAfter", "\"BalanceAfter\" >= 0");
                    table.CheckConstraint("CK_CoinTransactions_Kind", "\"Kind\" IN ('quiz_reward', 'shop_purchase', 'order_refund', 'admin_adjustment')");
                    table.ForeignKey(
                        name: "FK_CoinTransactions_Participants_ParticipantId",
                        column: x => x.ParticipantId,
                        principalTable: "Participants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlayerSessions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ParticipantId = table.Column<int>(type: "integer", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlayerSessions_Participants_ParticipantId",
                        column: x => x.ParticipantId,
                        principalTable: "Participants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ShopProducts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    PriceCoins = table.Column<int>(type: "integer", nullable: false),
                    StockQuantity = table.Column<int>(type: "integer", nullable: true),
                    ImageUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RequiresSize = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    AvailableSizes = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopProducts", x => x.Id);
                    table.CheckConstraint("CK_ShopProducts_PriceCoins", "\"PriceCoins\" > 0");
                    table.CheckConstraint("CK_ShopProducts_StockQuantity", "\"StockQuantity\" IS NULL OR \"StockQuantity\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "ShopOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrderCode = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: false),
                    ParticipantId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    ProductNameSnapshot = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UnitPriceCoins = table.Column<int>(type: "integer", nullable: false),
                    TotalCoins = table.Column<int>(type: "integer", nullable: false),
                    SelectedSize = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResolvedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ResolvedByAdmin = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopOrders", x => x.Id);
                    table.CheckConstraint("CK_ShopOrders_Quantity", "\"Quantity\" BETWEEN 1 AND 10");
                    table.CheckConstraint("CK_ShopOrders_Status", "\"Status\" IN ('pending', 'fulfilled', 'cancelled')");
                    table.CheckConstraint("CK_ShopOrders_TotalCoins", "\"TotalCoins\" > 0");
                    table.ForeignKey(
                        name: "FK_ShopOrders_Participants_ParticipantId",
                        column: x => x.ParticipantId,
                        principalTable: "Participants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShopOrders_ShopProducts_ProductId",
                        column: x => x.ProductId,
                        principalTable: "ShopProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_UploadedImages_Kind",
                table: "UploadedImages",
                sql: "\"Kind\" IN ('question', 'cover', 'product')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Participants_CoinBalance",
                table: "Participants",
                sql: "\"CoinBalance\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MonthlyCampaigns_CoinsPerPoint",
                table: "MonthlyCampaigns",
                sql: "\"CoinsPerPoint\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MonthlyCampaigns_RewardCoins",
                table: "MonthlyCampaigns",
                sql: "\"RewardCoins\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_CoinTransactions_Kind_ReferenceType_ReferenceId",
                table: "CoinTransactions",
                columns: new[] { "Kind", "ReferenceType", "ReferenceId" });

            migrationBuilder.CreateIndex(
                name: "IX_CoinTransactions_ParticipantId_CreatedAtUtc",
                table: "CoinTransactions",
                columns: new[] { "ParticipantId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSessions_ParticipantId_ExpiresAtUtc",
                table: "PlayerSessions",
                columns: new[] { "ParticipantId", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSessions_TokenHash",
                table: "PlayerSessions",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopOrders_OrderCode",
                table: "ShopOrders",
                column: "OrderCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopOrders_ParticipantId_CreatedAtUtc",
                table: "ShopOrders",
                columns: new[] { "ParticipantId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ShopOrders_ProductId",
                table: "ShopOrders",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ShopOrders_Status_CreatedAtUtc",
                table: "ShopOrders",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ShopProducts_IsActive_DisplayOrder",
                table: "ShopProducts",
                columns: new[] { "IsActive", "DisplayOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoinTransactions");

            migrationBuilder.DropTable(
                name: "PlayerSessions");

            migrationBuilder.DropTable(
                name: "ShopOrders");

            migrationBuilder.DropTable(
                name: "ShopProducts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UploadedImages_Kind",
                table: "UploadedImages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Participants_CoinBalance",
                table: "Participants");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MonthlyCampaigns_CoinsPerPoint",
                table: "MonthlyCampaigns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MonthlyCampaigns_RewardCoins",
                table: "MonthlyCampaigns");

            migrationBuilder.DropColumn(
                name: "CoinsAwarded",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "CoinBalance",
                table: "Participants");

            migrationBuilder.DropColumn(
                name: "CoinsPerPoint",
                table: "MonthlyCampaigns");

            migrationBuilder.DropColumn(
                name: "RewardCoins",
                table: "MonthlyCampaigns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UploadedImages_Kind",
                table: "UploadedImages",
                sql: "\"Kind\" IN ('question', 'cover')");
        }
    }
}
