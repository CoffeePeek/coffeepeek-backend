using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyMembershipConfiguration : IEntityTypeConfiguration<LoyaltyMembership>
{
    public void Configure(EntityTypeBuilder<LoyaltyMembership> entity)
    {
        entity.ToTable("LoyaltyMemberships", table => table.HasCheckConstraint("CK_LoyaltyMemberships_Values", "\"Threshold\" > 0 AND \"Progress\" >= 0 AND \"Progress\" <= \"Threshold\""));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.HasIndex(x => x.Id).IsUnique();
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasOne<LoyaltyProgram>().WithMany().HasForeignKey(x => new { x.BusinessId, x.ProgramId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LoyaltyRuleVersion>().WithMany().HasForeignKey(x => new { x.BusinessId, x.RuleVersionId, x.ProgramId, x.Threshold }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.ProgramId, x.Threshold }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.ProgramId, x.UserId }).IsUnique();
    }
}
