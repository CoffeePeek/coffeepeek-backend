using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class ShopCoffeeShelfItemConfiguration : IEntityTypeConfiguration<ShopCoffeeShelfItem>
{
    public void Configure(EntityTypeBuilder<ShopCoffeeShelfItem> entity)
    {
        entity.ToTable("ShopCoffeeShelfItems", table =>
            table.HasCheckConstraint("CK_ShopCoffeeShelfItems_Weight", "\"WeightGrams\" BETWEEN 1 AND 100000"));
        entity.HasKey(x => new { x.ShopId, x.CoffeeProductId, x.WeightGrams });
        entity.HasOne<CoffeeShop>().WithMany().HasForeignKey(x => x.ShopId).OnDelete(DeleteBehavior.Cascade);
        entity.HasOne<CoffeeProduct>().WithMany().HasForeignKey(x => x.CoffeeProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
