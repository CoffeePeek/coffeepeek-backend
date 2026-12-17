using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyPointConfiguration : IEntityTypeConfiguration<LoyaltyPoint>
{
    public void Configure(EntityTypeBuilder<LoyaltyPoint> entity)
    {
        entity.ToTable("LoyaltyPoints", table => table.HasCheckConstraint("CK_LoyaltyPoints_Revision", "\"OwnerBindingRevision\" >= 0"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.HasOne<LoyaltyBusiness>().WithMany().HasForeignKey(x => x.BusinessId).HasPrincipalKey(x => x.Id).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShop>().WithMany().HasForeignKey(x => x.ShopId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => x.ShopId).IsUnique().HasFilter("\"IsActive\" = true");
    }
}
