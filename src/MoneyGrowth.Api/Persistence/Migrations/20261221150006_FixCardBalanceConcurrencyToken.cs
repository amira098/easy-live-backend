using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoneyGrowth.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class FixCardBalanceConcurrencyToken : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.SqlServer")
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "UserCardBalances");

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "UserCardBalances",
                type: "varbinary(max)",
                nullable: false,
                defaultValue: new byte[] { 1 });
            return;
        }

        migrationBuilder.AlterColumn<byte[]>(
            name: "RowVersion",
            table: "UserCardBalances",
            type: "varbinary(max)",
            nullable: false,
            oldClrType: typeof(byte[]),
            oldType: "rowversion",
            oldRowVersion: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        if (migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.SqlServer")
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "UserCardBalances");

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "UserCardBalances",
                type: "rowversion",
                rowVersion: true,
                nullable: false);
            return;
        }

        migrationBuilder.AlterColumn<byte[]>(
            name: "RowVersion",
            table: "UserCardBalances",
            type: "rowversion",
            rowVersion: true,
            nullable: false,
            oldClrType: typeof(byte[]),
            oldType: "varbinary(max)");
    }
}
