using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Redemptions;

public sealed record RedemptionCatalogItem(
    Guid Id,
    CatalogItemType Type,
    string Name,
    decimal Price,
    string? ServiceCode);

public sealed record RedemptionAvailableBalance(
    Guid Id,
    Guid CardId,
    CardPlanEntitlementKind Kind,
    Guid? CategoryId,
    string? ServiceCode,
    decimal RemainingAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CardExpiresAt,
    UserCardStatus CardStatus);

public sealed record PlannedBalanceAllocation(
    Guid BalanceId,
    CardPlanEntitlementKind Kind,
    decimal AmountOrUnitsDeducted);

public sealed record PlannedRedemptionLine(
    RedemptionCatalogItem Item,
    int Quantity,
    decimal LineTotal,
    IReadOnlyList<PlannedBalanceAllocation> Allocations);

public sealed record RedemptionAllocationPlan(
    bool IsFullyCovered,
    decimal TotalAmount,
    IReadOnlyList<PlannedRedemptionLine> Lines);

public static class RedemptionAllocationPlanner
{
    public static RedemptionAllocationPlan Create(
        IReadOnlyList<RedemptionItemRequest> requestedItems,
        IReadOnlyDictionary<Guid, RedemptionCatalogItem> catalogItems,
        IReadOnlyList<RedemptionAvailableBalance> balances,
        Guid providerCategoryId,
        DateTimeOffset now)
    {
        var remainingAmounts = balances.ToDictionary(balance => balance.Id, balance => balance.RemainingAmount);
        var plannedLines = new List<PlannedRedemptionLine>(requestedItems.Count);
        decimal totalAmount = 0m;
        bool fullyCovered = true;

        foreach (RedemptionItemRequest requested in requestedItems)
        {
            RedemptionCatalogItem item = catalogItems[requested.CatalogItemId];
            decimal lineTotal = item.Price * requested.Quantity;
            totalAmount += lineTotal;
            var allocations = new List<PlannedBalanceAllocation>();

            if (item.Type == CatalogItemType.Goods)
            {
                decimal remainingCredit = lineTotal;
                AllocateCredit(
                    CardPlanEntitlementKind.GoodsCredit,
                    remainingCredit,
                    providerCategoryId,
                    now,
                    balances,
                    remainingAmounts,
                    allocations,
                    out decimal unallocatedCredit);
                fullyCovered &= unallocatedCredit == 0m;
            }
            else
            {
                int remainingQuantity = requested.Quantity;
                if (!string.IsNullOrWhiteSpace(item.ServiceCode))
                {
                    foreach (RedemptionAvailableBalance balance in GetEligibleBalances(
                        CardPlanEntitlementKind.ServiceUnits,
                        providerCategoryId,
                        now,
                        balances,
                        remainingAmounts))
                    {
                        if (!string.Equals(
                            balance.ServiceCode,
                            item.ServiceCode,
                            StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        decimal availableWholeUnits = decimal.Floor(remainingAmounts[balance.Id]);
                        decimal units = Math.Min(remainingQuantity, availableWholeUnits);
                        if (units <= 0m)
                        {
                            continue;
                        }

                        allocations.Add(new PlannedBalanceAllocation(
                            balance.Id,
                            balance.Kind,
                            units));
                        remainingAmounts[balance.Id] -= units;
                        remainingQuantity -= decimal.ToInt32(units);
                        if (remainingQuantity == 0)
                        {
                            break;
                        }
                    }
                }

                decimal remainingServiceCredit = item.Price * remainingQuantity;
                AllocateCredit(
                    CardPlanEntitlementKind.ServiceCredit,
                    remainingServiceCredit,
                    providerCategoryId,
                    now,
                    balances,
                    remainingAmounts,
                    allocations,
                    out decimal unallocatedServiceCredit);
                fullyCovered &= unallocatedServiceCredit == 0m;
            }

            plannedLines.Add(new PlannedRedemptionLine(
                item,
                requested.Quantity,
                lineTotal,
                allocations));
        }

        return new RedemptionAllocationPlan(fullyCovered, totalAmount, plannedLines);
    }

    private static void AllocateCredit(
        CardPlanEntitlementKind kind,
        decimal requiredAmount,
        Guid providerCategoryId,
        DateTimeOffset now,
        IReadOnlyList<RedemptionAvailableBalance> balances,
        IDictionary<Guid, decimal> remainingAmounts,
        ICollection<PlannedBalanceAllocation> allocations,
        out decimal unallocatedAmount)
    {
        decimal remaining = requiredAmount;
        foreach (RedemptionAvailableBalance balance in GetEligibleBalances(
            kind,
            providerCategoryId,
            now,
            balances,
            remainingAmounts))
        {
            decimal amount = Math.Min(remaining, remainingAmounts[balance.Id]);
            if (amount <= 0m)
            {
                continue;
            }

            allocations.Add(new PlannedBalanceAllocation(balance.Id, balance.Kind, amount));
            remainingAmounts[balance.Id] -= amount;
            remaining -= amount;
            if (remaining == 0m)
            {
                break;
            }
        }

        unallocatedAmount = remaining;
    }

    private static IEnumerable<RedemptionAvailableBalance> GetEligibleBalances(
        CardPlanEntitlementKind kind,
        Guid providerCategoryId,
        DateTimeOffset now,
        IReadOnlyList<RedemptionAvailableBalance> balances,
        IDictionary<Guid, decimal> remainingAmounts)
        => balances
            .Where(balance =>
                balance.Kind == kind &&
                remainingAmounts[balance.Id] > 0m &&
                balance.CardStatus == UserCardStatus.Active &&
                (balance.CardExpiresAt is null || balance.CardExpiresAt > now) &&
                (balance.CategoryId is null || balance.CategoryId == providerCategoryId))
            .OrderBy(balance => balance.CardExpiresAt is null)
            .ThenBy(balance => balance.CardExpiresAt)
            .ThenBy(balance => balance.CreatedAt);
}
