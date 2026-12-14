using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyProgramConfiguration : IEntityTypeConfiguration<LoyaltyProgram>
{
    public void Configure(EntityTypeBuilder<LoyaltyProgram> entity)
    {
        entity.ToTable("LoyaltyPrograms", table => table.HasCheckConstraint("CK_LoyaltyPrograms_Values", "\"Status\" BETWEEN 0 AND 4 AND (\"Status\" NOT IN (1, 2, 3) OR \"CurrentRuleVersionId\" IS NOT NULL)"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.HasOne<LoyaltyRuleVersion>().WithMany().HasForeignKey(x => new { x.BusinessId, x.CurrentRuleVersionId, ProgramId = x.Id }).HasPrincipalKey(x => new { x.BusinessId, x.Id, x.ProgramId }).OnDelete(DeleteBehavior.Restrict);
        entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
        entity.HasIndex(x => x.Id).IsUnique();
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasOne<LoyaltyBusiness>().WithMany().HasForeignKey(x => x.BusinessId).HasPrincipalKey(x => x.Id).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => x.BusinessId).IsUnique().HasFilter("\"Status\" IN (1, 2, 3)");
    }
}
