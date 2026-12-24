using FluentValidation;

namespace MoneyGrowth.Api.Features.Cards;

public sealed class PurchaseCardRequestValidator : AbstractValidator<PurchaseCardRequest>
{
    public PurchaseCardRequestValidator()
    {
        RuleFor(request => request.CardPlanId).NotEmpty();
    }
}

public sealed class CancelCardRequestValidator : AbstractValidator<CancelCardRequest>
{
    public CancelCardRequestValidator()
    {
        RuleFor(request => request.Reason)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(2000);
    }
}

public sealed class AdjustBalanceRequestValidator : AbstractValidator<AdjustBalanceRequest>
{
    public AdjustBalanceRequestValidator()
    {
        RuleFor(request => request.Amount).NotEqual(0m);
        RuleFor(request => request.Reason)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(2000);
    }
}
