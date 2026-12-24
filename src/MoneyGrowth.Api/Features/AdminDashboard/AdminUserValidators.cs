using FluentValidation;
using MoneyGrowth.Api.Auth;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class DisableUserRequestValidator : AbstractValidator<DisableUserRequest>
{
    public DisableUserRequestValidator()
    {
        RuleFor(request => request.Reason).NotEmpty().MinimumLength(3).MaximumLength(2000);
    }
}

public sealed class SetUserRolesRequestValidator : AbstractValidator<SetUserRolesRequest>
{
    private static readonly string[] AllowedRoles = [Roles.User, Roles.Admin];

    public SetUserRolesRequestValidator()
    {
        RuleFor(request => request.Roles)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(roles => roles.Count > 0)
            .WithMessage("At least one role must be selected.")
            .Must(roles => roles.All(role =>
                !string.IsNullOrWhiteSpace(role) &&
                AllowedRoles.Contains(role.Trim(), StringComparer.OrdinalIgnoreCase)))
            .WithMessage("Only User and Admin roles can be assigned here.");
    }
}
