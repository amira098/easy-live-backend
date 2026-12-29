using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoneyGrowth.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class Phase7AdminDashboardUsersReports : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CreatedAt",
            table: "AspNetUsers",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsActive",
            table: "AspNetUsers",
            type: "bit",
            nullable: false,
            defaultValue: true);

        bool isSqlite = migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite";
        if (isSqlite)
        {
            migrationBuilder.Sql(
                """UPDATE "AspNetUsers" SET "CreatedAt" = STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW') WHERE "CreatedAt" IS NULL;""");
        }
        else
        {
            migrationBuilder.Sql(
                "UPDATE [AspNetUsers] SET [CreatedAt] = TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00') WHERE [CreatedAt] IS NULL;");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "AspNetUsers",
                type: "datetimeoffset",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset",
                oldNullable: true);
        }

        migrationBuilder.CreateTable(
            name: "DashboardSections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TitleAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                SortOrder = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Target = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DashboardSections", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DashboardSections_IsEnabled_SortOrder",
            table: "DashboardSections",
            columns: new[] { "IsEnabled", "SortOrder" });

        migrationBuilder.CreateIndex(
            name: "IX_DashboardSections_Key",
            table: "DashboardSections",
            column: "Key",
            unique: true);

        if (isSqlite)
        {
            migrationBuilder.Sql(
                """
                INSERT OR IGNORE INTO "DashboardSections" ("Id", "Key", "Title", "TitleAr", "IsEnabled", "SortOrder", "Kind", "Target", "CreatedAt")
                VALUES
                    ('00000000-0000-7000-8000-000000000001', 'overview', 'Overview', 'نظرة عامة', 1, 10, 'Summary', 'overview', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000002', 'pending-cards', 'Pending card activations', 'بطاقات بانتظار التفعيل', 1, 20, 'Link', '/admin/cards?status=PendingPayment', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000003', 'sales', 'Sales', 'المبيعات', 1, 30, 'Report', 'sales', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000004', 'redemptions', 'Redemptions', 'الاستردادات', 1, 40, 'Report', 'redemptions', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000005', 'balances', 'Outstanding balances', 'الأرصدة المتبقية', 1, 50, 'Report', 'balances', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000006', 'expiring-cards', 'Expiring cards', 'بطاقات قرب الانتهاء', 1, 60, 'Report', 'expiring-cards', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000007', 'settlements', 'Settlements', 'التسويات', 1, 70, 'Report', 'settlements-summary', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000008', 'categories', 'Manage categories', 'إدارة الفئات', 1, 80, 'Link', '/admin/categories', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000009', 'providers', 'Manage providers', 'إدارة المزودين والفروع والموظفين', 1, 90, 'Link', '/admin/providers', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000010', 'card-plans', 'Manage card plans', 'إدارة مجموعات وخطط البطاقات', 1, 100, 'Link', '/admin/card-plan-groups', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000011', 'users', 'Users', 'المستخدمون', 1, 110, 'Link', '/admin/users', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW')),
                    ('00000000-0000-7000-8000-000000000012', 'audit-log', 'Audit log', 'سجل التدقيق', 1, 120, 'Link', '/admin/audit-logs', STRFTIME('%Y-%m-%d %H:%M:%f+00:00', 'NOW'));
                """);
        }
        else
        {
            migrationBuilder.Sql(
            """
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'overview')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000001', N'overview', N'Overview', N'نظرة عامة', 1, 10, N'Summary', N'overview', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'pending-cards')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000002', N'pending-cards', N'Pending card activations', N'بطاقات بانتظار التفعيل', 1, 20, N'Link', N'/admin/cards?status=PendingPayment', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'sales')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000003', N'sales', N'Sales', N'المبيعات', 1, 30, N'Report', N'sales', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'redemptions')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000004', N'redemptions', N'Redemptions', N'الاستردادات', 1, 40, N'Report', N'redemptions', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'balances')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000005', N'balances', N'Outstanding balances', N'الأرصدة المتبقية', 1, 50, N'Report', N'balances', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'expiring-cards')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000006', N'expiring-cards', N'Expiring cards', N'بطاقات قرب الانتهاء', 1, 60, N'Report', N'expiring-cards', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'settlements')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000007', N'settlements', N'Settlements', N'التسويات', 1, 70, N'Report', N'settlements-summary', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'categories')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000008', N'categories', N'Manage categories', N'إدارة الفئات', 1, 80, N'Link', N'/admin/categories', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'providers')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000009', N'providers', N'Manage providers', N'إدارة المزودين والفروع والموظفين', 1, 90, N'Link', N'/admin/providers', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'card-plans')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000010', N'card-plans', N'Manage card plans', N'إدارة مجموعات وخطط البطاقات', 1, 100, N'Link', N'/admin/card-plan-groups', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'users')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000011', N'users', N'Users', N'المستخدمون', 1, 110, N'Link', N'/admin/users', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                IF NOT EXISTS (SELECT 1 FROM [DashboardSections] WHERE [Key] = N'audit-log')
                    INSERT INTO [DashboardSections] ([Id], [Key], [Title], [TitleAr], [IsEnabled], [SortOrder], [Kind], [Target], [CreatedAt])
                    VALUES ('00000000-0000-7000-8000-000000000012', N'audit-log', N'Audit log', N'سجل التدقيق', 1, 120, N'Link', N'/admin/audit-logs', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));
                """);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DashboardSections");

        migrationBuilder.DropColumn(
            name: "CreatedAt",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "IsActive",
            table: "AspNetUsers");
    }
}
