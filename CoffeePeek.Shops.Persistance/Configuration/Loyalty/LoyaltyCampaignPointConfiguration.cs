using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;
public sealed class LoyaltyCampaignPointConfiguration : IEntityTypeConfiguration<LoyaltyCampaignPoint>
{
    public void Configure(EntityTypeBuilder<LoyaltyCampaignPoint> entity)
    {
        entity.ToTable("LoyaltyCampaignPoints");
        entity.HasKey(x => new { x.BusinessId, x.CampaignId, x.PointId });
        entity.HasOne<LoyaltyCampaign>().WithMany().HasForeignKey(x => new { x.BusinessId, x.CampaignId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyPoint>().WithMany().HasForeignKey(x => new { x.BusinessId, x.PointId }).OnDelete(DeleteBehavior.Restrict);
    }
}
