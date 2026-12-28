using Microsoft.Extensions.Hosting;

namespace MoneyGrowth.Api.Auth;

public sealed class ConsoleEmailSender(
    ILogger<ConsoleEmailSender> logger,
    IHostEnvironment environment) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (environment.IsDevelopment())
        {
            logger.LogInformation(
                "Development email to {ToEmail}. Subject={Subject}. TextBody={TextBody}",
                message.ToEmail,
                message.Subject,
                message.TextBody);
        }

        return Task.CompletedTask;
    }
}
