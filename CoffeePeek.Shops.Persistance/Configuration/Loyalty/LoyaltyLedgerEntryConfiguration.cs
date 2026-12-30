using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyLedgerEntryConfiguration : IEntityTypeConfiguration<LoyaltyLedgerEntry>
{
    public void Configure(EntityTypeBuilder<LoyaltyLedgerEntry> entity)
    {
        entity.ToTable("LoyaltyLedgerEntries", table => table.HasCheckConstraint("CK_LoyaltyLedgerEntries_Values", "\"Kind\" BETWEEN 0 AND 6 AND ((\"Kind\" IN (0, 5) AND \"StampDelta\" > 0) OR (\"Kind\" = 1 AND \"StampDelta\" < 0) OR (\"Kind\" IN (2, 3, 4) AND \"StampDelta\" = 0) OR \"Kind\" = 6)"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.Reason).HasMaxLength(2000);
        entity.HasOne<LoyaltyMembership>().WithMany().HasForeignKey(x => new { x.BusinessId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyOrder>().WithMany().HasForeignKey(x => new { x.BusinessId, x.OrderId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyCoupon>().WithMany().HasForeignKey(x => new { x.BusinessId, x.CouponId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyVisit>().WithMany().HasForeignKey(x => new { x.BusinessId, x.VisitId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyLedgerEntry>().WithMany().HasForeignKey(x => new { x.BusinessId, x.OriginEntryId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.MembershipId }).OnDelete(DeleteBehavior.Restrict);
    }
}
