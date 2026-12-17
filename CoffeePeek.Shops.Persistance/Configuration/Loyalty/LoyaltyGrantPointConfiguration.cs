using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;
public sealed class LoyaltyGrantPointConfiguration : IEntityTypeConfiguration<LoyaltyGrantPoint>
{
    public void Configure(EntityTypeBuilder<LoyaltyGrantPoint> entity)
    {
        entity.ToTable("LoyaltyGrantPoints");
        entity.HasKey(x => new { x.BusinessId, x.GrantId, x.PointId });
        entity.HasOne<LoyaltyStaffGrant>().WithMany().HasForeignKey(x => new { x.BusinessId, x.GrantId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyPoint>().WithMany().HasForeignKey(x => new { x.BusinessId, x.PointId }).OnDelete(DeleteBehavior.Restrict);
    }
}
