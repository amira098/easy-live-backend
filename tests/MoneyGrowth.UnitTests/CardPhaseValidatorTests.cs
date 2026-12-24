using MoneyGrowth.Api.Features.Cards;

namespace MoneyGrowth.UnitTests;

public sealed class CardPhaseValidatorTests
{
    [Fact]
    public void PurchaseRequiresPlanId()
    {
        var validator = new PurchaseCardRequestValidator();
        FluentValidation.Results.ValidationResult result =
            validator.Validate(new PurchaseCardRequest(Guid.Empty));
        Assert.Contains(result.Errors, error => error.PropertyName == "CardPlanId");
    }

    [Fact]
    public void CancelRequiresReason()
    {
        var validator = new CancelCardRequestValidator();
        FluentValidation.Results.ValidationResult result =
            validator.Validate(new CancelCardRequest(""));
        Assert.Contains(result.Errors, error => error.PropertyName == "Reason");
    }

    [Fact]
    public void AdjustmentRejectsZeroAndMissingReason()
    {
        var validator = new AdjustBalanceRequestValidator();
        FluentValidation.Results.ValidationResult result =
            validator.Validate(new AdjustBalanceRequest(0m, ""));
        Assert.Contains(result.Errors, error => error.PropertyName == "Amount");
        Assert.Contains(result.Errors, error => error.PropertyName == "Reason");
    }

    [Fact]
    public void AdjustmentAcceptsSignedNonZeroAmount()
    {
        var validator = new AdjustBalanceRequestValidator();
        Assert.True(validator.Validate(
            new AdjustBalanceRequest(-10m, "Customer refund")).IsValid);
    }
}
