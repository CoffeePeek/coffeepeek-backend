using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyCouponRestorationConfiguration : IEntityTypeConfiguration<LoyaltyCouponRestoration>
{
    public void Configure(EntityTypeBuilder<LoyaltyCouponRestoration> entity)
    {
        entity.ToTable("LoyaltyCouponRestorations");
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.Reason).HasMaxLength(2000).IsRequired();
        entity.HasOne<LoyaltyCoupon>().WithMany().HasForeignKey(x => new { x.BusinessId, x.CouponId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyLedgerEntry>().WithMany().HasForeignKey(x => new { x.BusinessId, x.OriginRedemptionId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.OriginRedemptionId }).IsUnique();
    }
}
