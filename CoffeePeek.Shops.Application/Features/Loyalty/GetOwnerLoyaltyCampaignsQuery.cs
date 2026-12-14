namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record GetOwnerLoyaltyCampaignsQuery(Guid ActorId, Guid BusinessId, Guid ProgramId, string? Cursor = null, int Limit = 20);
