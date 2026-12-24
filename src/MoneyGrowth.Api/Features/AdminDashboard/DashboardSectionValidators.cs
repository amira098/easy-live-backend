using FluentValidation;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class DashboardSectionUpdateRequestValidator
    : AbstractValidator<DashboardSectionUpdateRequest>
{
    public DashboardSectionUpdateRequestValidator()
    {
        RuleFor(request => request.Title).NotEmpty().MaximumLength(200);
        RuleFor(request => request.TitleAr).NotEmpty().MaximumLength(200);
        RuleFor(request => request.SortOrder).GreaterThanOrEqualTo(0);
    }
}
