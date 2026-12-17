using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;
public sealed class LoyaltyStaffInvitationConfiguration : IEntityTypeConfiguration<LoyaltyStaffInvitation>
{
    public void Configure(EntityTypeBuilder<LoyaltyStaffInvitation> entity)
    {
        entity.ToTable("LoyaltyStaffInvitations", t => t.HasCheckConstraint("CK_LoyaltyStaffInvitations_Validity",
            "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"ExpiresAtUtc\" <= \"CreatedAtUtc\" + interval '7 days' AND ((\"AcceptedAtUtc\" IS NULL AND \"AcceptRequestId\" IS NULL) OR (\"AcceptedAtUtc\" IS NOT NULL AND \"AcceptRequestId\" IS NOT NULL))"));
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.HasOne<LoyaltyBusiness>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
        entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
        entity.Property(x => x.ProtectedToken).HasMaxLength(4096).IsRequired();
        entity.HasIndex(x => new { x.BusinessId, x.CreatorUserId, x.RequestId }).IsUnique();
        entity.HasIndex(x => new { x.BusinessId, x.RecipientUserId, x.AcceptRequestId }).IsUnique().HasFilter("\"AcceptRequestId\" IS NOT NULL");
        entity.HasAlternateKey(x => new { x.BusinessId, x.Id, x.RecipientUserId });
    }
}
