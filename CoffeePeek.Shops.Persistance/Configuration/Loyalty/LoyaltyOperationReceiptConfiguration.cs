using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyOperationReceiptConfiguration : IEntityTypeConfiguration<LoyaltyOperationReceipt>
{
    public void Configure(EntityTypeBuilder<LoyaltyOperationReceipt> entity)
    {
        entity.ToTable("LoyaltyOperationReceipts");
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.Operation).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
        entity.Property(x => x.ResponseJson).HasColumnType("jsonb").IsRequired();
        entity.HasOne<LoyaltyBusiness>().WithMany().HasForeignKey(x => x.BusinessId).HasPrincipalKey(x => x.Id).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.ActorId, x.Operation, x.RequestId }).IsUnique().HasFilter("\"Operation\" = 'CreateBusiness'");
        entity.HasIndex(x => new { x.BusinessId, x.ActorId, x.Operation, x.RequestId }).IsUnique();
    }
}
