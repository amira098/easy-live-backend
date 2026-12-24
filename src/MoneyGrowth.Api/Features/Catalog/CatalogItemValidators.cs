using FluentValidation;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed class CatalogItemUpsertRequestValidator : AbstractValidator<CatalogItemUpsertRequest>
{
    public CatalogItemUpsertRequestValidator()
    {
        RuleFor(request => request.Type).IsInEnum();
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.Description).MaximumLength(2000).When(request => request.Description is not null);
        RuleFor(request => request.ImageUrl).MaximumLength(2048).When(request => request.ImageUrl is not null);
        RuleFor(request => request.Price).GreaterThan(0).LessThanOrEqualTo(999999999999999999m);
        RuleFor(request => request.Unit).MaximumLength(50).When(request => request.Unit is not null);
        RuleFor(request => request.ServiceCode)
            .MaximumLength(50)
            .Matches("^[A-Za-z0-9_-]+$")
            .When(request => request.ServiceCode is not null);
    }
}

public sealed class BulkCatalogPriceUpdateRequestValidator : AbstractValidator<BulkCatalogPriceUpdateRequest>
{
    public BulkCatalogPriceUpdateRequestValidator()
    {
        RuleFor(request => request.Mode).Equal(BulkPriceMode.FixedList);
        RuleFor(request => request.Items).NotEmpty();
        RuleForEach(request => request.Items).ChildRules(item =>
        {
            item.RuleFor(update => update.ItemId).NotEmpty();
            item.RuleFor(update => update.Price).GreaterThan(0);
        });
        RuleFor(request => request.Items)
            .Must(items => items.Select(item => item.ItemId).Distinct().Count() == items.Count)
            .WithMessage("Duplicate item IDs are not allowed.");
    }
}
