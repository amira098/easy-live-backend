namespace MoneyGrowth.Api.Auth;

public sealed record EmailMessage(
    string ToEmail,
    string Subject,
    string HtmlBody,
    string TextBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

public sealed class EmailSenderException(string message, Exception? innerException = null)
    : Exception(message, innerException);
