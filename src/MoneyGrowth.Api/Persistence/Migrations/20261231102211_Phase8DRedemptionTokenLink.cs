using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoneyGrowth.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class Phase8DRedemptionTokenLink : Migration
{
    private const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // On SQLite, EF adds a foreign key by rebuilding the table with SQL Server column types, which SQLite rejects.
        // Adding the column together with its foreign key needs no rebuild.
        bool isSqlite = migrationBuilder.ActiveProvider == SqliteProvider;
        if (isSqlite)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "Redemptions" ADD COLUMN "RedemptionTokenId" uniqueidentifier NULL
                    CONSTRAINT "FK_Redemptions_RedemptionTokens_RedemptionTokenId"
                    REFERENCES "RedemptionTokens" ("Id") ON DELETE RESTRICT;
                """);
        }
        else
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RedemptionTokenId",
                table: "Redemptions",
                type: "uniqueidentifier",
                nullable: true);
        }

        migrationBuilder.CreateIndex(
            name: "IX_Redemptions_RedemptionTokenId",
            table: "Redemptions",
            column: "RedemptionTokenId",
            unique: true,
            filter: "[RedemptionTokenId] IS NOT NULL");

        if (!isSqlite)
        {
            migrationBuilder.AddForeignKey(
                name: "FK_Redemptions_RedemptionTokens_RedemptionTokenId",
                table: "Redemptions",
                column: "RedemptionTokenId",
                principalTable: "RedemptionTokens",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        if (migrationBuilder.ActiveProvider == SqliteProvider)
        {
            migrationBuilder.DropIndex(
                name: "IX_Redemptions_RedemptionTokenId",
                table: "Redemptions");
            migrationBuilder.Sql("ALTER TABLE \"Redemptions\" DROP COLUMN \"RedemptionTokenId\";");
            return;
        }

        migrationBuilder.DropForeignKey(
            name: "FK_Redemptions_RedemptionTokens_RedemptionTokenId",
            table: "Redemptions");

        migrationBuilder.DropIndex(
            name: "IX_Redemptions_RedemptionTokenId",
            table: "Redemptions");

        migrationBuilder.DropColumn(
            name: "RedemptionTokenId",
            table: "Redemptions");
    }
}
