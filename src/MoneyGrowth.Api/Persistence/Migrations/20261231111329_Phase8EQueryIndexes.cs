using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoneyGrowth.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class Phase8EQueryIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_UserCards_Status",
            table: "UserCards");

        migrationBuilder.DropIndex(
            name: "IX_Redemptions_ProviderId_CreatedAt",
            table: "Redemptions");

        migrationBuilder.DropIndex(
            name: "IX_RedemptionLines_RedemptionId",
            table: "RedemptionLines");

        migrationBuilder.DropIndex(
            name: "IX_LedgerEntries_UserCardBalanceId",
            table: "LedgerEntries");

        migrationBuilder.CreateIndex(
            name: "IX_UserCards_ActivatedAt",
            table: "UserCards",
            column: "ActivatedAt")
            .Annotation("SqlServer:Include", new[] { "Status", "CardPlanGroupId", "GroupName", "CardPlanId", "PlanName", "CategoryId", "PricePaid" });

        migrationBuilder.CreateIndex(
            name: "IX_UserCards_PurchasedAt",
            table: "UserCards",
            column: "PurchasedAt");

        migrationBuilder.CreateIndex(
            name: "IX_UserCards_Status_ExpiresAt",
            table: "UserCards",
            columns: new[] { "Status", "ExpiresAt" });

        migrationBuilder.CreateIndex(
            name: "IX_UserCards_Status_PurchasedAt",
            table: "UserCards",
            columns: new[] { "Status", "PurchasedAt" })
            .Annotation("SqlServer:Include", new[] { "PricePaid" });

        migrationBuilder.CreateIndex(
            name: "IX_Settlements_IsDeleted_CreatedAt",
            table: "Settlements",
            columns: new[] { "IsDeleted", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_CreatedAt",
            table: "Redemptions",
            column: "CreatedAt")
            .Annotation("SqlServer:Include", new[] { "Status", "ProviderId", "BranchId", "CashierUserId", "TotalAmount" });

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_ProviderId_CreatedAt",
            table: "Redemptions",
            columns: new[] { "ProviderId", "CreatedAt" })
            .Annotation("SqlServer:Include", new[] { "Status", "BranchId", "CashierUserId", "TotalAmount" });

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_ProviderId_ReversedAt",
            table: "Redemptions",
            columns: new[] { "ProviderId", "ReversedAt" },
            filter: "[Status] = 'Reversed'");

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionLines_RedemptionId",
            table: "RedemptionLines",
            column: "RedemptionId")
            .Annotation("SqlServer:Include", new[] { "CatalogItemId", "Quantity", "UnitPriceSnapshot", "LineTotal" });

        migrationBuilder.CreateIndex(
            name: "IX_LedgerEntries_UserCardBalanceId_CreatedAt",
            table: "LedgerEntries",
            columns: new[] { "UserCardBalanceId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_AdminAuditLogs_CreatedAt",
            table: "AdminAuditLogs",
            column: "CreatedAt")
            .Annotation("SqlServer:Include", new[] { "Action" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_UserCards_ActivatedAt",
            table: "UserCards");

        migrationBuilder.DropIndex(
            name: "IX_UserCards_PurchasedAt",
            table: "UserCards");

        migrationBuilder.DropIndex(
            name: "IX_UserCards_Status_ExpiresAt",
            table: "UserCards");

        migrationBuilder.DropIndex(
            name: "IX_UserCards_Status_PurchasedAt",
            table: "UserCards");

        migrationBuilder.DropIndex(
            name: "IX_Settlements_IsDeleted_CreatedAt",
            table: "Settlements");

        migrationBuilder.DropIndex(
            name: "IX_Redemptions_CreatedAt",
            table: "Redemptions");

        migrationBuilder.DropIndex(
            name: "IX_Redemptions_ProviderId_CreatedAt",
            table: "Redemptions");

        migrationBuilder.DropIndex(
            name: "IX_Redemptions_ProviderId_ReversedAt",
            table: "Redemptions");

        migrationBuilder.DropIndex(
            name: "IX_RedemptionLines_RedemptionId",
            table: "RedemptionLines");

        migrationBuilder.DropIndex(
            name: "IX_LedgerEntries_UserCardBalanceId_CreatedAt",
            table: "LedgerEntries");

        migrationBuilder.DropIndex(
            name: "IX_AdminAuditLogs_CreatedAt",
            table: "AdminAuditLogs");

        migrationBuilder.CreateIndex(
            name: "IX_UserCards_Status",
            table: "UserCards",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_ProviderId_CreatedAt",
            table: "Redemptions",
            columns: new[] { "ProviderId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_RedemptionLines_RedemptionId",
            table: "RedemptionLines",
            column: "RedemptionId");

        migrationBuilder.CreateIndex(
            name: "IX_LedgerEntries_UserCardBalanceId",
            table: "LedgerEntries",
            column: "UserCardBalanceId");
    }
}
