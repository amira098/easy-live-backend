using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Catalog;

namespace MoneyGrowth.UnitTests;

public sealed class CatalogValidatorTests
{
    [Fact]
    public void CategoryValidator_RejectsEmptyNamesAndNegativeSortOrder()
    {
        var validator = new CategoryUpsertRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CategoryUpsertRequest("", "", null, -1, true));

        Assert.Contains(result.Errors, error => error.PropertyName == "Name");
        Assert.Contains(result.Errors, error => error.PropertyName == "NameAr");
        Assert.Contains(result.Errors, error => error.PropertyName == "SortOrder");
    }

    [Fact]
    public void ProviderValidator_RejectsInvalidEmailAndCommission()
    {
        var validator = new CreateProviderRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CreateProviderRequest(Guid.Empty, "", null, "bad-email", 101m));

        Assert.Contains(result.Errors, error => error.PropertyName == "CategoryId");
        Assert.Contains(result.Errors, error => error.PropertyName == "Name");
        Assert.Contains(result.Errors, error => error.PropertyName == "OwnerEmail");
        Assert.Contains(result.Errors, error => error.PropertyName == "CommissionPercent");
    }

    [Fact]
    public void BranchValidator_RejectsOutOfRangeCoordinates()
    {
        var validator = new CreateBranchRequestValidator();

        FluentValidation.Results.ValidationResult result = validator.Validate(
            new CreateBranchRequest("Main", "Address", 91m, -181m));

        Assert.Contains(result.Errors, error => error.PropertyName == "Latitude");
        Assert.Contains(result.Errors, error => error.PropertyName == "Longitude");
    }

    [Fact]
    public void StaffValidator_AcceptsKnownRoles()
    {
        var validator = new AssignStaffRequestValidator();

        Assert.True(validator.Validate(
            new AssignStaffRequest(Guid.NewGuid(), Guid.NewGuid(), StaffRole.Cashier)).IsValid);
        Assert.True(validator.Validate(
            new AssignStaffRequest(Guid.NewGuid(), Guid.NewGuid(), StaffRole.Manager)).IsValid);
    }
}
