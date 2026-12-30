using FluentValidation;

namespace MoneyGrowth.Api.Features.Staff;

public sealed class CreateStaffAccountRequestValidator : AbstractValidator<CreateStaffAccountRequest>
{
    public CreateStaffAccountRequestValidator()
    {
        RuleFor(request => request.FullName).NotEmpty().MaximumLength(100);
        RuleFor(request => request.Email).NotEmpty().MaximumLength(256).EmailAddress();
        RuleFor(request => request.Phone)
            .Matches(@"^\+?[0-9][0-9 \-]{5,28}[0-9]$")
            .WithMessage("Phone must contain 7 to 30 digits, spaces or hyphens, with an optional leading +.")
            .When(request => request.Phone is not null);
        RuleFor(request => request.Role).IsInEnum();
    }
}
