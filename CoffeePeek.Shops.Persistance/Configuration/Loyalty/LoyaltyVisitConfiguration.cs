using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyVisitConfiguration : IEntityTypeConfiguration<LoyaltyVisit>
{
    public void Configure(EntityTypeBuilder<LoyaltyVisit> entity)
    {
        entity.ToTable("LoyaltyVisits", t => t.HasCheckConstraint("CK_LoyaltyVisits_Values",
            """("Qr" = 0 AND "ShownByUserId" IS NULL OR "Qr" = 1 AND "ShownByUserId" IS NOT NULL) AND "Result" IN (0, 1)"""));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.HasIndex(x => new { x.BusinessId, x.MembershipId, x.PointId, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.BusinessId, x.PointId, x.CreatedAtUtc, x.Id });
        entity.HasOne<LoyaltyMembership>().WithMany().HasForeignKey(x => new { x.BusinessId, x.MembershipId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyPoint>().WithMany().HasForeignKey(x => new { x.BusinessId, x.PointId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyRuleVersion>().WithMany().HasForeignKey(x => new { x.BusinessId, x.RuleVersionId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
