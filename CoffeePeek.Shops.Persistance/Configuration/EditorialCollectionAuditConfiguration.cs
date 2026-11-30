using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class EditorialCollectionAuditConfiguration : IEntityTypeConfiguration<EditorialCollectionAudit>
{
    public void Configure(EntityTypeBuilder<EditorialCollectionAudit> entity)
    {
        entity.ToTable("EditorialCollectionAudits");
        entity.HasKey(c => c.Id);
        entity.Property(c => c.Action).HasMaxLength(30).IsRequired();
        entity.HasIndex(c => new { c.CollectionId, c.CreatedAtUtc });
        entity.HasOne<EditorialCollection>().WithMany().HasForeignKey(c => c.CollectionId).OnDelete(DeleteBehavior.Restrict);
        // Actor is historical metadata, deliberately independent of Account lifetime.
    }
}
