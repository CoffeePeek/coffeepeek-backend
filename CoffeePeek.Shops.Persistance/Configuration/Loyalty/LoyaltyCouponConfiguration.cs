using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyCouponConfiguration : IEntityTypeConfiguration<LoyaltyCoupon>
{
    public void Configure(EntityTypeBuilder<LoyaltyCoupon> entity)
    {
        entity.ToTable("LoyaltyCoupons", table => table.HasCheckConstraint("CK_LoyaltyCoupons_Values", "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"Status\" BETWEEN 0 AND 3 AND ((\"CampaignId\" IS NOT NULL AND \"SourceOrderId\" IS NULL AND \"SourceCycle\" IS NULL) OR (\"CampaignId\" IS NULL AND \"SourceOrderId\" IS NOT NULL AND \"SourceCycle\" IS NOT NULL AND \"SourceCycle\" > 0)) AND (\"SourceOrderId\" IS NULL OR \"DiscountPercent\" IS NULL) AND (\"DiscountPercent\" IS NULL OR (\"DiscountPercent\" > 0 AND \"DiscountPercent\" <= 100))"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.DrinkIds).HasField("_drinkIds").UsePropertyAccessMode(PropertyAccessMode.Field).HasColumnType("uuid[]").IsRequired();
        entity.HasIndex(x => x.Id).IsUnique();
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasOne<LoyaltyMembership>().WithMany().HasForeignKey(x => new { x.BusinessId, x.MembershipId, x.UserId }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.UserId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyCampaign>().WithMany().HasForeignKey(x => new { x.BusinessId, x.CampaignId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyOrder>().WithMany().HasForeignKey(x => new { x.BusinessId, x.SourceOrderId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.CampaignId, x.UserId }).IsUnique().HasFilter("\"CampaignId\" IS NOT NULL");
        entity.HasIndex(x => new { x.BusinessId, x.SourceOrderId, x.SourceCycle }).IsUnique().HasFilter("\"SourceOrderId\" IS NOT NULL");
    }
}
