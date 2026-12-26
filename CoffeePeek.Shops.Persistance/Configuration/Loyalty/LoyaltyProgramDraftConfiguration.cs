using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;
public sealed class LoyaltyProgramDraftConfiguration : IEntityTypeConfiguration<LoyaltyProgramDraft>
{
    public void Configure(EntityTypeBuilder<LoyaltyProgramDraft> entity)
    {
        entity.ToTable("LoyaltyProgramDrafts", t =>
        {
            t.HasCheckConstraint("CK_LoyaltyProgramDrafts_Terms",
            "\"Threshold\" > 0 AND \"RewardValidityDays\" > 0 AND cardinality(\"EligibleDrinkIds\") > 0 AND cardinality(\"RewardDrinkIds\") > 0 AND cardinality(\"PointIds\") > 0");
            t.HasCheckConstraint("CK_LoyaltyProgramDrafts_GuestTerms", LoyaltyGuestTermsSql.Check);
        });
        entity.Property(x => x.StampIntervalHours).HasDefaultValue(LoyaltyGuestTerms.DefaultStampIntervalHours);
        entity.Property(x => x.PrintedQrStamps).HasDefaultValue(true);
        entity.HasKey(x => new { x.BusinessId, x.ProgramId });
        entity.HasOne<LoyaltyProgram>().WithMany().HasForeignKey(x => new { x.BusinessId, x.ProgramId }).OnDelete(DeleteBehavior.Restrict);
        entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
        entity.Property(x => x.EligibleDrinkIds).HasField("_eligibleDrinkIds").UsePropertyAccessMode(PropertyAccessMode.Field).HasColumnType("uuid[]").IsRequired();
        entity.Property(x => x.RewardDrinkIds).HasField("_rewardDrinkIds").UsePropertyAccessMode(PropertyAccessMode.Field).HasColumnType("uuid[]").IsRequired();
        entity.Property(x => x.PointIds).HasField("_pointIds").UsePropertyAccessMode(PropertyAccessMode.Field).HasColumnType("uuid[]").IsRequired();
    }
}
