using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;
public sealed class LoyaltyInvitationPointConfiguration : IEntityTypeConfiguration<LoyaltyInvitationPoint>
{
    public void Configure(EntityTypeBuilder<LoyaltyInvitationPoint> entity)
    {
        entity.ToTable("LoyaltyInvitationPoints");
        entity.HasKey(x => new { x.BusinessId, x.InvitationId, x.PointId });
        entity.HasOne<LoyaltyStaffInvitation>().WithMany().HasForeignKey(x => new { x.BusinessId, x.InvitationId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyPoint>().WithMany().HasForeignKey(x => new { x.BusinessId, x.PointId }).OnDelete(DeleteBehavior.Restrict);
    }
}
