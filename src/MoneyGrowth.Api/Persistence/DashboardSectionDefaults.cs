using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence;

public static class DashboardSectionDefaults
{
    public static IReadOnlyList<DashboardSection> Create()
    =>
    [
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000001"),
            Key = "overview",
            Title = "Overview",
            TitleAr = "نظرة عامة",
            SortOrder = 10,
            Kind = DashboardSectionKind.Summary,
            Target = "overview"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000002"),
            Key = "pending-cards",
            Title = "Pending card activations",
            TitleAr = "بطاقات بانتظار التفعيل",
            SortOrder = 20,
            Kind = DashboardSectionKind.Link,
            Target = "/admin/cards?status=PendingPayment"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000003"),
            Key = "sales",
            Title = "Sales",
            TitleAr = "المبيعات",
            SortOrder = 30,
            Kind = DashboardSectionKind.Report,
            Target = "sales"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000004"),
            Key = "redemptions",
            Title = "Redemptions",
            TitleAr = "الاستردادات",
            SortOrder = 40,
            Kind = DashboardSectionKind.Report,
            Target = "redemptions"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000005"),
            Key = "balances",
            Title = "Outstanding balances",
            TitleAr = "الأرصدة المتبقية",
            SortOrder = 50,
            Kind = DashboardSectionKind.Report,
            Target = "balances"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000006"),
            Key = "expiring-cards",
            Title = "Expiring cards",
            TitleAr = "بطاقات قرب الانتهاء",
            SortOrder = 60,
            Kind = DashboardSectionKind.Report,
            Target = "expiring-cards"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000007"),
            Key = "settlements",
            Title = "Settlements",
            TitleAr = "التسويات",
            SortOrder = 70,
            Kind = DashboardSectionKind.Report,
            Target = "settlements-summary"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000008"),
            Key = "categories",
            Title = "Manage categories",
            TitleAr = "إدارة الفئات",
            SortOrder = 80,
            Kind = DashboardSectionKind.Link,
            Target = "/admin/categories"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000009"),
            Key = "providers",
            Title = "Manage providers",
            TitleAr = "إدارة المزودين والفروع والموظفين",
            SortOrder = 90,
            Kind = DashboardSectionKind.Link,
            Target = "/admin/providers"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000010"),
            Key = "card-plans",
            Title = "Manage card plans",
            TitleAr = "إدارة مجموعات وخطط البطاقات",
            SortOrder = 100,
            Kind = DashboardSectionKind.Link,
            Target = "/admin/card-plan-groups"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000011"),
            Key = "users",
            Title = "Users",
            TitleAr = "المستخدمون",
            SortOrder = 110,
            Kind = DashboardSectionKind.Link,
            Target = "/admin/users"
        },
        new()
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000012"),
            Key = "audit-log",
            Title = "Audit log",
            TitleAr = "سجل التدقيق",
            SortOrder = 120,
            Kind = DashboardSectionKind.Link,
            Target = "/admin/audit-logs"
        }
    ];
}
