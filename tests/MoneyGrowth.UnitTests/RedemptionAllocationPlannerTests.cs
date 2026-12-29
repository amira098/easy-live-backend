using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Redemptions;

namespace MoneyGrowth.UnitTests;

public sealed class RedemptionAllocationPlannerTests
{
    private static readonly Guid ProviderCategoryId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void GoodsUseGoodsCredit()
    {
        Guid itemId = Guid.NewGuid();
        RedemptionAllocationPlan plan = Plan(
            itemId,
            CatalogItemType.Goods,
            12m,
            2,
            [
                Balance(CardPlanEntitlementKind.ServiceCredit, 100m),
                Balance(CardPlanEntitlementKind.ServiceUnits, 5m, serviceCode: "WASH"),
                Balance(CardPlanEntitlementKind.GoodsCredit, 24m)
            ]);

        Assert.True(plan.IsFullyCovered);
        Assert.Equal(24m, plan.TotalAmount);
        Assert.Equal(24m, Assert.Single(Assert.Single(plan.Lines).Allocations).AmountOrUnitsDeducted);
    }

    [Fact]
    public void ServicesUseMatchingUnitsBeforeServiceCreditFallback()
    {
        Guid itemId = Guid.NewGuid();
        RedemptionAllocationPlan plan = Plan(
            itemId,
            CatalogItemType.Service,
            5m,
            3,
            [
                Balance(CardPlanEntitlementKind.GoodsCredit, 100m),
                Balance(CardPlanEntitlementKind.ServiceCredit, 10m),
                Balance(CardPlanEntitlementKind.ServiceUnits, 1m, serviceCode: "WASH")
            ],
            serviceCode: "wash");

        PlannedRedemptionLine line = Assert.Single(plan.Lines);
        Assert.True(plan.IsFullyCovered);
        Assert.Collection(
            line.Allocations.OrderBy(allocation => allocation.Kind),
            allocation =>
            {
                Assert.Equal(CardPlanEntitlementKind.ServiceCredit, allocation.Kind);
                Assert.Equal(10m, allocation.AmountOrUnitsDeducted);
            },
            allocation =>
            {
                Assert.Equal(CardPlanEntitlementKind.ServiceUnits, allocation.Kind);
                Assert.Equal(1m, allocation.AmountOrUnitsDeducted);
            });
    }

    [Fact]
    public void UsesBalancesBySoonestExpiryThenOldestCreated()
    {
        Guid itemId = Guid.NewGuid();
        RedemptionAvailableBalance old = Balance(
            CardPlanEntitlementKind.GoodsCredit,
            10m,
            expiresAt: Now.AddDays(10),
            createdAt: Now.AddDays(-5));
        RedemptionAvailableBalance newer = Balance(
            CardPlanEntitlementKind.GoodsCredit,
            10m,
            expiresAt: Now.AddDays(10),
            createdAt: Now.AddDays(-1));
        RedemptionAvailableBalance laterExpiry = Balance(
            CardPlanEntitlementKind.GoodsCredit,
            10m,
            expiresAt: Now.AddDays(20));

        RedemptionAllocationPlan plan = Plan(
            itemId,
            CatalogItemType.Goods,
            15m,
            1,
            [laterExpiry, newer, old]);

        Assert.True(plan.IsFullyCovered);
        Assert.Collection(
            Assert.Single(plan.Lines).Allocations,
            first => Assert.Equal(old.Id, first.BalanceId),
            second => Assert.Equal(newer.Id, second.BalanceId));
    }

    [Fact]
    public void CategorySpecificBalanceCannotBeUsedByAnotherCategory()
    {
        RedemptionAllocationPlan plan = Plan(
            Guid.NewGuid(),
            CatalogItemType.Goods,
            1m,
            1,
            [Balance(CardPlanEntitlementKind.GoodsCredit, 10m, categoryId: Guid.NewGuid())]);

        Assert.False(plan.IsFullyCovered);
        Assert.Empty(Assert.Single(plan.Lines).Allocations);
    }

    [Fact]
    public void GroupBalanceWithNullCategoryCanBeUsedAnywhere()
    {
        RedemptionAllocationPlan plan = Plan(
            Guid.NewGuid(),
            CatalogItemType.Goods,
            10m,
            1,
            [Balance(CardPlanEntitlementKind.GoodsCredit, 10m, categoryId: null)]);

        Assert.True(plan.IsFullyCovered);
    }

    [Fact]
    public void ExpiredOrInactiveCardBalancesAreSkipped()
    {
        RedemptionAvailableBalance expired = Balance(
            CardPlanEntitlementKind.GoodsCredit,
            10m,
            expiresAt: Now);
        RedemptionAvailableBalance inactive = Balance(
            CardPlanEntitlementKind.GoodsCredit,
            10m,
            cardStatus: UserCardStatus.Cancelled);

        RedemptionAllocationPlan plan = Plan(
            Guid.NewGuid(),
            CatalogItemType.Goods,
            1m,
            1,
            [expired, inactive]);

        Assert.False(plan.IsFullyCovered);
    }

    [Fact]
    public void InsufficientTotalIsReportedWithoutClaimingCoverage()
    {
        RedemptionAllocationPlan plan = Plan(
            Guid.NewGuid(),
            CatalogItemType.Goods,
            10m,
            2,
            [Balance(CardPlanEntitlementKind.GoodsCredit, 15m)]);

        Assert.False(plan.IsFullyCovered);
        Assert.Equal(20m, plan.TotalAmount);
    }

    private static RedemptionAllocationPlan Plan(
        Guid itemId,
        CatalogItemType type,
        decimal price,
        int quantity,
        IReadOnlyList<RedemptionAvailableBalance> balances,
        string? serviceCode = null)
    {
        var catalogItem = new RedemptionCatalogItem(
            itemId,
            type,
            "Item",
            price,
            serviceCode);
        return RedemptionAllocationPlanner.Create(
            [new RedemptionItemRequest(itemId, quantity)],
            new Dictionary<Guid, RedemptionCatalogItem> { [itemId] = catalogItem },
            balances,
            ProviderCategoryId,
            Now);
    }

    private static RedemptionAvailableBalance Balance(
        CardPlanEntitlementKind kind,
        decimal amount,
        Guid? categoryId = null,
        string? serviceCode = null,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? createdAt = null,
        UserCardStatus cardStatus = UserCardStatus.Active)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            kind,
            categoryId,
            serviceCode,
            amount,
            createdAt ?? Now.AddDays(-2),
            expiresAt,
            cardStatus);
}
