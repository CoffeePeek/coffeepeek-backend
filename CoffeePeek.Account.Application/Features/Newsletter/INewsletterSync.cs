namespace CoffeePeek.Account.Application.Features.Newsletter;

public interface INewsletterSync
{
    Task<bool> ProcessOneAsync(Guid segmentId, CancellationToken ct);
    Task SuppressAsync(Guid contactId, string email, DateTimeOffset occurredAt, CancellationToken ct);
}
