using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;
public sealed class LoyaltyRulePointConfiguration : IEntityTypeConfiguration<LoyaltyRulePoint>
{
    public void Configure(EntityTypeBuilder<LoyaltyRulePoint> entity)
    {
        entity.ToTable("LoyaltyRulePoints");
        entity.HasKey(x => new { x.BusinessId, x.RuleVersionId, x.PointId });
        entity.HasOne<LoyaltyRuleVersion>().WithMany().HasForeignKey(x => new { x.BusinessId, x.RuleVersionId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyPoint>().WithMany().HasForeignKey(x => new { x.BusinessId, x.PointId }).OnDelete(DeleteBehavior.Restrict);
    }
}
