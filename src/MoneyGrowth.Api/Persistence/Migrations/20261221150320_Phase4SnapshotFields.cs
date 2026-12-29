using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoneyGrowth.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class Phase4SnapshotFields : Migration
{
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            string stringType = migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite"
                ? "TEXT"
                : "nvarchar(max)";
            migrationBuilder.AddColumn<string>(
                name: "EntitlementsSnapshot",
                table: "UserCards",
                type: stringType,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "ValidityDaysSnapshot",
                table: "UserCards",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EntitlementsSnapshot",
                table: "UserCards");

            migrationBuilder.DropColumn(
                name: "ValidityDaysSnapshot",
                table: "UserCards");
    }
}
