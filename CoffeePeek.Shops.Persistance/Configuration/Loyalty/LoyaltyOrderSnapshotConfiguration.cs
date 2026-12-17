using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyOrderSnapshotConfiguration : IEntityTypeConfiguration<LoyaltyOrderSnapshot>
{
    public void Configure(EntityTypeBuilder<LoyaltyOrderSnapshot> entity)
    {
        entity.ToTable("LoyaltyOrderSnapshots");
        entity.HasKey(x => new { x.BusinessId, x.OrderId });
        entity.Property(x => x.PayloadJson).HasColumnType("jsonb").IsRequired();
        entity.HasOne<LoyaltyOrder>().WithMany().HasForeignKey(x => new { x.BusinessId, Id = x.OrderId }).OnDelete(DeleteBehavior.Restrict);
    }
}
