using System.Collections.Concurrent;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
namespace CoffeePeek.Shops.Infrastructure.Tests.Attribution;

internal sealed class AttributionTestAccounts : IAttributionAccountLookup
{
    public ConcurrentDictionary<Guid, AttributionAccountDto> Items { get; } = new();
    public bool Unavailable
    {
        get; set;
    }
    public Task<AttributionAccountDto?> GetAsync(Guid userId, CancellationToken ct)
    {
        if (Unavailable)
            throw new AttributionException("Account unavailable.", 503, "DEPENDENCY_UNAVAILABLE");
        return Task.FromResult(Items.GetValueOrDefault(userId));
    }
    public Guid Add(bool enabled = true)
    {
        var id = Guid.NewGuid();
        Items[id] = new(id, DateTimeOffset.UtcNow.AddMinutes(-5), enabled, "test-v1");
        return id;
    }
}
