using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyPaperTransferConfiguration : IEntityTypeConfiguration<LoyaltyPaperTransfer>
{
    public void Configure(EntityTypeBuilder<LoyaltyPaperTransfer> entity)
    {
        entity.ToTable("LoyaltyPaperTransfers", table => table.HasCheckConstraint("CK_LoyaltyPaperTransfers_Values", "\"VerifiedStampCount\" > 0"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.Reason).HasMaxLength(2000).IsRequired();
        entity.HasOne<LoyaltyMembership>().WithMany().HasForeignKey(x => new { x.BusinessId, x.MembershipId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.MembershipId }).IsUnique();
    }
}
