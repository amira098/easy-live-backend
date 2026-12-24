using FluentValidation;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Catalog;

public sealed class CategoryUpsertRequestValidator : AbstractValidator<CategoryUpsertRequest>
{
    public CategoryUpsertRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(100);
        RuleFor(request => request.NameAr).NotEmpty().MaximumLength(100);
        RuleFor(request => request.IconUrl).MaximumLength(2048).When(request => request.IconUrl is not null);
        RuleFor(request => request.SortOrder).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateProviderRequestValidator : AbstractValidator<CreateProviderRequest>
{
    public CreateProviderRequestValidator()
    {
        RuleFor(request => request.CategoryId).NotEmpty();
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.LogoUrl).MaximumLength(2048).When(request => request.LogoUrl is not null);
        RuleFor(request => request.OwnerEmail).NotEmpty().MaximumLength(256).EmailAddress();
        RuleFor(request => request.CommissionPercent).InclusiveBetween(0, 100);
    }
}

public sealed class UpdateProviderRequestValidator : AbstractValidator<UpdateProviderRequest>
{
    public UpdateProviderRequestValidator()
    {
        RuleFor(request => request.CategoryId).NotEmpty();
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.LogoUrl).MaximumLength(2048).When(request => request.LogoUrl is not null);
        RuleFor(request => request.CommissionPercent).InclusiveBetween(0, 100);
    }
}

public sealed class CreateBranchRequestValidator : AbstractValidator<CreateBranchRequest>
{
    public CreateBranchRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.Address).NotEmpty().MaximumLength(500);
        RuleFor(request => request.Latitude).InclusiveBetween(-90m, 90m);
        RuleFor(request => request.Longitude).InclusiveBetween(-180m, 180m);
    }
}

public sealed class UpdateBranchRequestValidator : AbstractValidator<UpdateBranchRequest>
{
    public UpdateBranchRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(150);
        RuleFor(request => request.Address).NotEmpty().MaximumLength(500);
        RuleFor(request => request.Latitude).InclusiveBetween(-90m, 90m);
        RuleFor(request => request.Longitude).InclusiveBetween(-180m, 180m);
    }
}

public sealed class AssignStaffRequestValidator : AbstractValidator<AssignStaffRequest>
{
    public AssignStaffRequestValidator()
    {
        RuleFor(request => request.UserId).NotEmpty();
        RuleFor(request => request.BranchId).NotEmpty();
        RuleFor(request => request.Role)
            .IsInEnum()
            .Must(role => role is StaffRole.Cashier or StaffRole.Manager);
    }
}
