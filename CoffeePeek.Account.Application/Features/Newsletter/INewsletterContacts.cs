namespace CoffeePeek.Account.Application.Features.Newsletter;

public interface INewsletterContacts
{
    Task<Guid?> FindAsync(string email, CancellationToken ct);
    Task<Guid> CreateAsync(string email, CancellationToken ct);
    Task<bool> IsDeliverableAsync(Guid contactId, string email, CancellationToken ct);
    Task SetMembershipAsync(Guid contactId, Guid segmentId, bool member, CancellationToken ct);
}
