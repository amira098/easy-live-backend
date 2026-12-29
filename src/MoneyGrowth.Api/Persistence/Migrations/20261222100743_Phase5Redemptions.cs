using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoneyGrowth.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class Phase5Redemptions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        string binaryType = migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite"
            ? "BLOB"
            : "varbinary(max)";
        migrationBuilder.CreateTable(
            name: "Redemptions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProviderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CashierUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                IdempotencyKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Redemptions", x => x.Id);
                table.ForeignKey(
                    name: "FK_Redemptions_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Redemptions_Branches_BranchId",
                    column: x => x.BranchId,
                    principalTable: "Branches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Redemptions_Providers_ProviderId",
                    column: x => x.ProviderId,
                    principalTable: "Providers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RedemptionTokens",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                UsedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                FailedAttempts = table.Column<int>(type: "int", nullable: false),
                RowVersion = table.Column<byte[]>(type: binaryType, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RedemptionTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_RedemptionTokens_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RedemptionLines",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RedemptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CatalogItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                ItemNameSnapshot = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Quantity = table.Column<int>(type: "int", nullable: false),
                UnitPriceSnapshot = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RedemptionLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_RedemptionLines_CatalogItems_CatalogItemId",
                    column: x => x.CatalogItemId,
                    principalTable: "CatalogItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RedemptionLines_Redemptions_RedemptionId",
                    column: x => x.RedemptionId,
                    principalTable: "Redemptions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RedemptionLineAllocations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RedemptionLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserCardBalanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AmountOrUnitsDeducted = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RedemptionLineAllocations", x => x.Id);
                table.ForeignKey(
                    name: "FK_RedemptionLineAllocations_RedemptionLines_RedemptionLineId",
                    column: x => x.RedemptionLineId,
                    principalTable: "RedemptionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_RedemptionLineAllocations_UserCardBalances_UserCardBalanceId",
                    column: x => x.UserCardBalanceId,
                    principalTable: "UserCardBalances",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionLineAllocations_RedemptionLineId",
            table: "RedemptionLineAllocations",
            column: "RedemptionLineId");

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionLineAllocations_UserCardBalanceId",
            table: "RedemptionLineAllocations",
            column: "UserCardBalanceId");

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionLines_CatalogItemId",
            table: "RedemptionLines",
            column: "CatalogItemId");

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionLines_RedemptionId",
            table: "RedemptionLines",
            column: "RedemptionId");

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_BranchId_IdempotencyKey",
            table: "Redemptions",
            columns: new[] { "BranchId", "IdempotencyKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_ProviderId_CreatedAt",
            table: "Redemptions",
            columns: new[] { "ProviderId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_UserId_CreatedAt",
            table: "Redemptions",
            columns: new[] { "UserId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionTokens_TokenHash",
            table: "RedemptionTokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionTokens_UserId",
            table: "RedemptionTokens",
            column: "UserId",
            unique: true,
            filter: "[Status] = 'Active'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RedemptionLineAllocations");

        migrationBuilder.DropTable(
            name: "RedemptionTokens");

        migrationBuilder.DropTable(
            name: "RedemptionLines");

        migrationBuilder.DropTable(
            name: "Redemptions");
    }
}
