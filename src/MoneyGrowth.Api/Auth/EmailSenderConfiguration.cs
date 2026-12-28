using Microsoft.Extensions.Options;

namespace MoneyGrowth.Api.Auth;

public static class EmailSenderConfiguration
{
    public static IServiceCollection AddConfiguredEmailSender(
        this IServiceCollection services,
        IHostEnvironment environment)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            services.AddSingleton<IEmailSender, ConsoleEmailSender>();
        }
        else if (environment.IsProduction() &&
            !services.Any(descriptor => descriptor.ServiceType == typeof(IEmailSender)))
        {
            services.AddSingleton<IEmailSender, DisabledEmailSender>();
        }

        return services;
    }

    public static void Validate(
        IServiceCollection services,
        AuthSettings settings,
        IHostEnvironment environment)
    {
        if (!environment.IsProduction() ||
            (!settings.RequireConfirmedEmail && !settings.PasswordResetEnabled))
        {
            return;
        }

        bool hasRealSender = services.Any(descriptor =>
            descriptor.ServiceType == typeof(IEmailSender) &&
            descriptor.ImplementationType != typeof(ConsoleEmailSender) &&
            descriptor.ImplementationType != typeof(DisabledEmailSender) &&
            descriptor.ImplementationInstance is not ConsoleEmailSender &&
            descriptor.ImplementationInstance is not DisabledEmailSender);
        if (!hasRealSender)
        {
            throw new InvalidOperationException(
                "Production requires a real IEmailSender when confirmed email or password reset is enabled.");
        }
    }
}
