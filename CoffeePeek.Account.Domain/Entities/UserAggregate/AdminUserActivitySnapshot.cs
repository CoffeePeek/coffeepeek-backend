namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public sealed record AdminUserActivitySnapshot(IReadOnlyDictionary<Guid, AdminUserActivityCounts> Counts, Guid[] PublishedRoasterIds);
