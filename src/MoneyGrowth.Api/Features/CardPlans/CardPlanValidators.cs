using FluentValidation;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.CardPlans;

public sealed class CardPlanGroupUpsertRequestValidator : AbstractValidator<CardPlanGroupUpsertRequest>
{
    public CardPlanGroupUpsertRequestValidator()
    {
        RuleFor(request => request.Type).IsInEnum();
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(request => request.Description).MaximumLength(2000)
            .When(request => request.Description is not null);
        RuleFor(request => request.ImageUrl).MaximumLength(2048)
            .When(request => request.ImageUrl is not null);
        RuleFor(request => request.SortOrder).GreaterThanOrEqualTo(0);
        RuleFor(request => request.CategoryId)
            .NotNull()
            .When(request => request.Type == CardPlanGroupType.Category);
        RuleFor(request => request.CategoryId)
            .Null()
            .When(request => request.Type == CardPlanGroupType.Group);
    }
}

public sealed class CreateCardPlanRequestValidator : AbstractValidator<CreateCardPlanRequest>
{
    public CreateCardPlanRequestValidator()
    {
        RuleFor(request => request.CardPlanGroupId).NotEmpty();
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.Price).GreaterThan(0);
        RuleFor(request => request.ValidityDays)
            .GreaterThan(0)
            .When(request => request.ValidityDays is not null);
        RuleFor(request => request.SortOrder).GreaterThanOrEqualTo(0);
        RuleFor(request => request.Entitlements).NotEmpty();
        RuleForEach(request => request.Entitlements)
            .SetValidator(new CardPlanEntitlementRequestValidator());
    }
}

public sealed class UpdateCardPlanRequestValidator : AbstractValidator<UpdateCardPlanRequest>
{
    public UpdateCardPlanRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.Price).GreaterThan(0);
        RuleFor(request => request.ValidityDays)
            .GreaterThan(0)
            .When(request => request.ValidityDays is not null);
        RuleFor(request => request.SortOrder).GreaterThanOrEqualTo(0);
    }
}

public sealed class CardPlanEntitlementRequestValidator : AbstractValidator<CardPlanEntitlementRequest>
{
    public CardPlanEntitlementRequestValidator()
    {
        RuleFor(request => request.Kind).IsInEnum();
        RuleFor(request => request.Amount).GreaterThan(0);
        RuleFor(request => request.ServiceCode).MaximumLength(50)
            .Matches("^[A-Za-z0-9_-]+$")
            .When(request => request.ServiceCode is not null);
    }
}
