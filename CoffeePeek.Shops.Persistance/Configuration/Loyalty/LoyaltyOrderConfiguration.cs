using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyOrderConfiguration : IEntityTypeConfiguration<LoyaltyOrder>
{
    public void Configure(EntityTypeBuilder<LoyaltyOrder> entity)
    {
        entity.ToTable("LoyaltyOrders", table => table.HasCheckConstraint("CK_LoyaltyOrders_Values", "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"QuoteRevision\" > 0 AND \"State\" BETWEEN 0 AND 4"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.HasIndex(x => x.Id).IsUnique();
        entity.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasOne<LoyaltyMembership>().WithMany().HasForeignKey(x => new { x.BusinessId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyPoint>().WithMany().HasForeignKey(x => new { x.BusinessId, x.PointId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyCoupon>().WithMany().HasForeignKey(x => new { x.BusinessId, x.SelectedCouponId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.SelectedCouponId }).IsUnique().HasFilter("\"State\" = 0 AND \"SelectedCouponId\" IS NOT NULL");
        entity.HasIndex(x => new { x.BusinessId, x.ClientOrderId }).IsUnique();
        entity.HasIndex(x => new { x.BusinessId, x.MembershipId }).IsUnique().HasFilter("\"State\" = 0");
    }
}
