using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.CardPlans;

namespace MoneyGrowth.UnitTests;

public sealed class CardPlanValidatorTests
{
    [Fact]
    public void CategoryGroupRequiresCategoryId()
    {
        var validator = new CardPlanGroupUpsertRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CardPlanGroupUpsertRequest(
                CardPlanGroupType.Category,
                null,
                "Category",
                "فئة",
                null,
                null,
                true,
                0));

        Assert.Contains(result.Errors, error => error.PropertyName == "CategoryId");
    }

    [Fact]
    public void GroupTypeMustNotHaveCategoryId()
    {
        var validator = new CardPlanGroupUpsertRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CardPlanGroupUpsertRequest(
                CardPlanGroupType.Group,
                Guid.NewGuid(),
                "Al-Mostafa",
                "المصطفى",
                null,
                null,
                true,
                0));

        Assert.Contains(result.Errors, error => error.PropertyName == "CategoryId");
    }

    [Fact]
    public void PlanWithNoEntitlementsIsRejected()
    {
        var validator = new CreateCardPlanRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CreateCardPlanRequest(
                Guid.NewGuid(),
                "Tier",
                100m,
                30,
                true,
                1,
                []));

        Assert.Contains(result.Errors, error => error.PropertyName == "Entitlements");
    }

    [Fact]
    public void PlanRequiresPositivePriceAndEntitlementAmount()
    {
        var validator = new CreateCardPlanRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CreateCardPlanRequest(
                Guid.NewGuid(),
                "Tier",
                0m,
                30,
                true,
                1,
                [new CardPlanEntitlementRequest(
                    CardPlanEntitlementKind.GoodsCredit,
                    0m,
                    null,
                    null)]));

        Assert.Contains(result.Errors, error => error.PropertyName == "Price");
        Assert.Contains(result.Errors, error => error.PropertyName.Contains("Entitlements"));
    }
}
