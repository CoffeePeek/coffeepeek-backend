using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

public sealed class LoyaltyReviewCaseConfiguration : IEntityTypeConfiguration<LoyaltyReviewCase>
{
    public void Configure(EntityTypeBuilder<LoyaltyReviewCase> entity)
    {
        entity.ToTable("LoyaltyReviewCases");
        entity.HasKey(x => new { x.BusinessId, x.Id });
        entity.Property(x => x.ReasonCode).HasMaxLength(64).IsRequired();
        entity.HasOne<LoyaltyOrder>().WithMany().HasForeignKey(x => new { x.BusinessId, x.OrderId }).HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.BusinessId, x.OrderId }).IsUnique();
    }
}
