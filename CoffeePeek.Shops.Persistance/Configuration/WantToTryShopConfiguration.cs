using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class WantToTryShopConfiguration : IEntityTypeConfiguration<WantToTryShop>
{
    public void Configure(EntityTypeBuilder<WantToTryShop> entity)
    {
        entity.ToTable("WantToTryShops");
        entity.HasKey(x => new { x.UserId, x.ShopId });
        entity.HasOne<CoffeeShop>().WithMany().HasForeignKey(x => x.ShopId).OnDelete(DeleteBehavior.Cascade);
    }
}
