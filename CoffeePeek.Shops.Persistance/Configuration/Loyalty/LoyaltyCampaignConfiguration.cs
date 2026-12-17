using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyCampaignConfiguration : IEntityTypeConfiguration<LoyaltyCampaign>
{
    public void Configure(EntityTypeBuilder<LoyaltyCampaign> entity)
    {
        entity.ToTable("LoyaltyCampaigns", table => table.HasCheckConstraint("CK_LoyaltyCampaigns_Values", "\"Limit\" > 0 AND \"IssuedCount\" >= 0 AND \"IssuedCount\" <= \"Limit\" AND \"ExpiresAtUtc\" > \"CreatedAtUtc\" AND ((\"Kind\" = 0 AND \"DiscountPercent\" IS NOT NULL AND \"DiscountPercent\" > 0 AND \"DiscountPercent\" <= 100) OR (\"Kind\" = 1 AND \"DiscountPercent\" IS NULL))"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
        entity.Property(x => x.DrinkIds).HasField("_drinkIds").UsePropertyAccessMode(PropertyAccessMode.Field).HasColumnType("uuid[]").IsRequired();
        entity.HasIndex(x => x.Id).IsUnique();
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasOne<LoyaltyProgram>().WithMany().HasForeignKey(x => new { x.BusinessId, x.ProgramId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
