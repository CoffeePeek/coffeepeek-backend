using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class EditorialCollectionRevisionItemConfiguration : IEntityTypeConfiguration<EditorialCollectionRevisionItem>
{
    public void Configure(EntityTypeBuilder<EditorialCollectionRevisionItem> entity)
    {
        entity.ToTable("EditorialCollectionRevisionItems");
        entity.HasKey(c => new { c.RevisionId, c.ShopId });
        entity.HasIndex(c => new { c.RevisionId, c.Position }).IsUnique();
        entity.Property(c => c.NoteRu).HasMaxLength(300);
        entity.Property(c => c.NoteBe).HasMaxLength(300);
        // No shop FK: withdrawn/deleted places must remain visible as editor placeholders.
    }
}
