using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;
public sealed class LoyaltyStaffGrantConfiguration : IEntityTypeConfiguration<LoyaltyStaffGrant>
{
    public void Configure(EntityTypeBuilder<LoyaltyStaffGrant> entity)
    {
        entity.ToTable("LoyaltyStaffGrants", t => t.HasCheckConstraint("CK_LoyaltyStaffGrants_Revocation",
            "\"Revision\" >= 0 AND ((\"IsActive\" AND \"RevokedAtUtc\" IS NULL AND \"RevokedByUserId\" IS NULL AND \"RevokeRequestId\" IS NULL) OR (NOT \"IsActive\" AND \"RevokedAtUtc\" IS NOT NULL AND \"RevokedByUserId\" IS NOT NULL AND \"RevokeRequestId\" IS NOT NULL))"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasOne<LoyaltyStaffInvitation>().WithMany().HasForeignKey(x => new { x.BusinessId, x.InvitationId, RecipientUserId = x.UserId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id, x.RecipientUserId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.RevokedByUserId, x.RevokeRequestId }).IsUnique().HasFilter("\"RevokeRequestId\" IS NOT NULL");
        entity.HasIndex(x => new { x.BusinessId, x.InvitationId }).IsUnique();
        entity.HasIndex(x => new { x.BusinessId, x.UserId }).IsUnique().HasFilter("\"IsActive\" = true");
    }
}
