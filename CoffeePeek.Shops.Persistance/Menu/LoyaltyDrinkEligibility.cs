using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Menu;
public sealed class LoyaltyDrinkEligibility(ShopsDbContext db) : ILoyaltyDrinkEligibility
{
    public async Task RequireActiveAsync(Guid[] drinkIds, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Publication validation requires the mutation transaction.");
        var rows = await db.CoffeeDrinkDefinitions.FromSqlInterpolated($"SELECT * FROM \"CoffeeDrinkDefinitions\" WHERE \"Id\" = ANY({drinkIds}) ORDER BY \"Id\" FOR SHARE")
            .AsNoTracking().ToArrayAsync(ct);
        if (rows.Length != drinkIds.Distinct().Count() || rows.Any(x => !x.IsActive))
            throw new ValidationException("Select active drink definitions.");
    }
}
