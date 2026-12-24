using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Catalog;

namespace MoneyGrowth.UnitTests;

public sealed class CatalogItemValidatorTests
{
    [Fact]
    public void ItemValidator_RejectsInvalidValues()
    {
        var validator = new CatalogItemUpsertRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CatalogItemUpsertRequest(
                CatalogItemType.Goods,
                "",
                new string('x', 2001),
                new string('x', 2049),
                0m,
                new string('x', 51),
                null,
                true));

        Assert.Contains(result.Errors, error => error.PropertyName == "Name");
        Assert.Contains(result.Errors, error => error.PropertyName == "Description");
        Assert.Contains(result.Errors, error => error.PropertyName == "ImageUrl");
        Assert.Contains(result.Errors, error => error.PropertyName == "Price");
        Assert.Contains(result.Errors, error => error.PropertyName == "Unit");
    }

    [Fact]
    public void ItemValidator_AllowsOptionalServiceCode()
    {
        var validator = new CatalogItemUpsertRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CatalogItemUpsertRequest(
                CatalogItemType.Service,
                "Wash",
                null,
                null,
                25m,
                "service",
                null,
                true));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void BulkValidator_RejectsDuplicatesZeroPricesAndWrongMode()
    {
        var validator = new BulkCatalogPriceUpdateRequestValidator();
        Guid itemId = Guid.NewGuid();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new BulkCatalogPriceUpdateRequest(
                (BulkPriceMode)99,
                [
                    new CatalogItemPriceUpdate(itemId, 0m),
                    new CatalogItemPriceUpdate(itemId, 10m)
                ]));

        Assert.Contains(result.Errors, error => error.PropertyName == "Mode");
        Assert.Contains(result.Errors, error => error.PropertyName == "Items");
    }

    [Fact]
    public void BulkValidator_AcceptsFixedList()
    {
        var validator = new BulkCatalogPriceUpdateRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new BulkCatalogPriceUpdateRequest(
                BulkPriceMode.FixedList,
                [new CatalogItemPriceUpdate(Guid.NewGuid(), 12.50m)]));

        Assert.True(result.IsValid);
    }
}
