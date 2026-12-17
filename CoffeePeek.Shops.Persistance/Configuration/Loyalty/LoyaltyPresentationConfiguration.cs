using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyPresentationConfiguration : IEntityTypeConfiguration<LoyaltyPresentation>
{
    public void Configure(EntityTypeBuilder<LoyaltyPresentation> entity)
    {
        entity.ToTable("LoyaltyPresentations", t => t.HasCheckConstraint("CK_LoyaltyPresentations_Values",
            """(("Purpose" = 'Accrual' AND "CouponId" IS NULL) OR ("Purpose" = 'Redeem' AND "CouponId" IS NOT NULL)) AND "ExpiresAtUtc" = "CreatedAtUtc" + interval '60 seconds' AND ("OrderId" IS NULL OR "RevokedAtUtc" IS NULL) AND length("TokenHash") = 64"""));
        entity.HasKey(x => x.Id);
        entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Purpose).HasMaxLength(8).IsRequired();
        entity.HasIndex(x => x.TokenHash).IsUnique();
        entity.HasIndex(x => new { x.BusinessId, x.UserId, x.RequestId }).IsUnique();
        entity.HasIndex(x => new { x.BusinessId, x.MembershipId }).IsUnique().HasFilter("\"RevokedAtUtc\" IS NULL AND \"OrderId\" IS NULL");
        entity.HasIndex(x => new { x.BusinessId, x.OrderId }).IsUnique().HasFilter("\"OrderId\" IS NOT NULL");
        entity.HasOne<LoyaltyMembership>().WithMany().HasForeignKey(x => new { x.BusinessId, x.MembershipId, x.UserId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id, x.UserId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyCoupon>().WithMany().HasForeignKey(x => new { x.BusinessId, x.CouponId, x.MembershipId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyOrder>().WithMany().HasForeignKey(x => new { x.BusinessId, x.OrderId, x.MembershipId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
    }
}
