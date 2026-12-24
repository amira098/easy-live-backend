using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoneyGrowth.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class Phase3CardPlans : Migration
{
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CardPlanGroups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ImageUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardPlanGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CardPlanGroups_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CardPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CardPlanGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ValidityDays = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardPlans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CardPlans_CardPlanGroups_CardPlanGroupId",
                        column: x => x.CardPlanGroupId,
                        principalTable: "CardPlanGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CardPlanEntitlements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CardPlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ServiceCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardPlanEntitlements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CardPlanEntitlements_CardPlans_CardPlanId",
                        column: x => x.CardPlanId,
                        principalTable: "CardPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CardPlanEntitlements_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CardPlanEntitlements_CardPlanId",
                table: "CardPlanEntitlements",
                column: "CardPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_CardPlanEntitlements_CategoryId",
                table: "CardPlanEntitlements",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_CardPlanEntitlements_ServiceCode",
                table: "CardPlanEntitlements",
                column: "ServiceCode");

            migrationBuilder.CreateIndex(
                name: "IX_CardPlanGroups_CategoryId",
                table: "CardPlanGroups",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_CardPlanGroups_SortOrder",
                table: "CardPlanGroups",
                column: "SortOrder");

            migrationBuilder.CreateIndex(
                name: "IX_CardPlanGroups_Type_CategoryId",
                table: "CardPlanGroups",
                columns: new[] { "Type", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_CardPlans_CardPlanGroupId_SortOrder",
                table: "CardPlans",
                columns: new[] { "CardPlanGroupId", "SortOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CardPlanEntitlements");

            migrationBuilder.DropTable(
                name: "CardPlans");

            migrationBuilder.DropTable(
                name: "CardPlanGroups");
    }
}
