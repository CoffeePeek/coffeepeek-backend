using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shops.Application.Abstractions;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

/// <summary>Synthetic accounts: the username is "u" with the first digits of the id.</summary>
internal sealed class LoyaltyProfiles(IReadOnlySet<Guid> known) : IProfileAddressLookup
{
    public static string Name(Guid id) => "u" + id.ToString("N")[..12];

    public Task<PublicAddressMetadata?> ResolveAsync(string slug, CancellationToken ct) => throw new NotSupportedException();
    public Task<PublicAddressMetadata[]> GetByIdsAsync(Guid[] ids, CancellationToken ct) => throw new NotSupportedException();

    public async Task<PublicProfileSummaryDto?> FindByUsernameAsync(string username, CancellationToken ct) =>
        (await GetProfilesByIdsAsync([.. known.Where(x => Name(x) == username)], ct)).SingleOrDefault();

    public Task<PublicProfileSummaryDto[]> GetProfilesByIdsAsync(Guid[] ids, CancellationToken ct) => Task.FromResult(ids.Where(known.Contains)
        .Select(x => new PublicProfileSummaryDto(new(x, Name(x), "/users/" + Name(x), 0), null) { UserName = Name(x) }).ToArray());
}
