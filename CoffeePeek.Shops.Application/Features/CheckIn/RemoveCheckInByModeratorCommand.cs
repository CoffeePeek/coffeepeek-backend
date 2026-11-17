namespace CoffeePeek.Shops.Application.Features.CheckIn;

public sealed record RemoveCheckInByModeratorCommand(Guid Id, Guid ModeratorId, int ExpectedRevision, string Reason);
