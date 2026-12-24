using FluentValidation;

namespace MoneyGrowth.Api.Features.Redemptions;

public sealed class RedemptionTokenRequestValidator : AbstractValidator<RedemptionTokenRequest>
{
    public RedemptionTokenRequestValidator()
    {
        RuleFor(request => request.Token).NotEmpty().MaximumLength(100);
    }
}

public sealed class RedemptionQuoteRequestValidator : AbstractValidator<RedemptionQuoteRequest>
{
    public RedemptionQuoteRequestValidator()
    {
        RuleFor(request => request.Token).NotEmpty().MaximumLength(100);
        RuleFor(request => request.Items).NotEmpty();
        RuleForEach(request => request.Items).ChildRules(item =>
        {
            item.RuleFor(line => line.CatalogItemId).NotEmpty();
            item.RuleFor(line => line.Quantity).GreaterThan(0);
        });
    }
}

public sealed class ConfirmRedemptionRequestValidator : AbstractValidator<ConfirmRedemptionRequest>
{
    public ConfirmRedemptionRequestValidator()
    {
        RuleFor(request => request.Token).NotEmpty().MaximumLength(100);
        RuleFor(request => request.IdempotencyKey).NotEmpty().MaximumLength(200);
        RuleFor(request => request.Items).NotEmpty();
        RuleForEach(request => request.Items).ChildRules(item =>
        {
            item.RuleFor(line => line.CatalogItemId).NotEmpty();
            item.RuleFor(line => line.Quantity).GreaterThan(0);
        });
    }
}
