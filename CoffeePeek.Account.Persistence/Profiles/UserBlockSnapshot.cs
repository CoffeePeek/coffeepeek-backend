namespace CoffeePeek.Account.Persistence.Profiles;

internal sealed record UserBlockSnapshot(string Revision, int Count, bool ContainsAuthor);
