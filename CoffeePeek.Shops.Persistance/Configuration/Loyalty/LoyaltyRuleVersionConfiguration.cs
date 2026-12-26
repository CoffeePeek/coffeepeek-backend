using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyRuleVersionConfiguration : IEntityTypeConfiguration<LoyaltyRuleVersion>
{
    public void Configure(EntityTypeBuilder<LoyaltyRuleVersion> entity)
    {
        entity.ToTable("LoyaltyRuleVersions", table =>
        {
            table.HasCheckConstraint("CK_LoyaltyRuleVersions_Values", "\"Number\" > 0 AND \"Threshold\" > 0 AND \"RewardValidityDays\" > 0 AND cardinality(\"EligibleDrinkIds\") > 0 AND cardinality(\"RewardDrinkIds\") > 0");
            table.HasCheckConstraint("CK_LoyaltyRuleVersions_GuestTerms", LoyaltyGuestTermsSql.Check);
        });
        entity.Property(x => x.StampIntervalHours).HasDefaultValue(LoyaltyGuestTerms.DefaultStampIntervalHours);
        entity.Property(x => x.PrintedQrStamps).HasDefaultValue(true);
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.EligibleDrinkIds).HasField("_eligibleDrinkIds").UsePropertyAccessMode(PropertyAccessMode.Field).HasColumnType("uuid[]").IsRequired();
        entity.Property(x => x.RewardDrinkIds).HasField("_rewardDrinkIds").UsePropertyAccessMode(PropertyAccessMode.Field).HasColumnType("uuid[]").IsRequired();
        entity.HasOne<LoyaltyProgram>().WithMany().HasForeignKey(x => new { x.BusinessId, x.ProgramId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.ProgramId, x.Number }).IsUnique();
    }
}
