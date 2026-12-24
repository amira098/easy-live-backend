using FluentValidation;

namespace MoneyGrowth.Api.Features.Settlements;

public sealed class GenerateSettlementRequestValidator : AbstractValidator<GenerateSettlementRequest>
{
    public GenerateSettlementRequestValidator()
    {
        RuleFor(request => request.ProviderId).NotEmpty();
        RuleFor(request => request.PeriodStart).NotEmpty();
        RuleFor(request => request.PeriodEnd)
            .NotEmpty()
            .GreaterThanOrEqualTo(request => request.PeriodStart)
            .LessThan(DateOnly.MaxValue);
    }
}

public sealed class PaySettlementRequestValidator : AbstractValidator<PaySettlementRequest>
{
    public PaySettlementRequestValidator()
    {
        RuleFor(request => request.PaymentReference)
            .NotEmpty()
            .MaximumLength(200);
    }
}

public sealed class ReverseRedemptionRequestValidator : AbstractValidator<ReverseRedemptionRequest>
{
    public ReverseRedemptionRequestValidator()
    {
        RuleFor(request => request.Reason)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(2000);
    }
}
