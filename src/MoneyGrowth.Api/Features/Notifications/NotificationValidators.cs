using FluentValidation;

namespace MoneyGrowth.Api.Features.Notifications;

public sealed class RegisterDeviceRequestValidator : AbstractValidator<RegisterDeviceRequest>
{
    public RegisterDeviceRequestValidator()
    {
        RuleFor(request => request.Token)
            .NotEmpty()
            .MaximumLength(2048);
        RuleFor(request => request.Platform)
            .IsInEnum();
    }
}
