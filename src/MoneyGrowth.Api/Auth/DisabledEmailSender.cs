namespace MoneyGrowth.Api.Auth;

public sealed class DisabledEmailSender : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        => throw new InvalidOperationException(
            "Email delivery is disabled. Configure a real IEmailSender to send confirmation or password-reset emails.");
}
