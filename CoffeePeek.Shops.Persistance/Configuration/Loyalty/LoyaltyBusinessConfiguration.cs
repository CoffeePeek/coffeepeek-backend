using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyBusinessConfiguration : IEntityTypeConfiguration<LoyaltyBusiness>
{
    public void Configure(EntityTypeBuilder<LoyaltyBusiness> entity)
    {
        entity.ToTable("LoyaltyBusinesses");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
    }
}
