namespace TripSplit.Domain.Auth;

public interface IEmailSender
{
    Task SendCodeAsync(string email, string code, CancellationToken cancellationToken);
}
