namespace CoffeePeek.Account.Application.Common.Interfaces;

public interface ISupportEmailSender
{
    Task<Guid> SendAsync(string email, string message, CancellationToken ct);
}
