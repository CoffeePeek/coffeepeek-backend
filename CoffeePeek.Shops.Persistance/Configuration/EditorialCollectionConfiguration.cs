using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class EditorialCollectionConfiguration : IEntityTypeConfiguration<EditorialCollection>
{
    public void Configure(EntityTypeBuilder<EditorialCollection> entity)
    {
        entity.ToTable("EditorialCollections", t => t.HasCheckConstraint("CK_EditorialCollections_Status", "\"Status\" IN ('Draft', 'Published', 'Hidden')"));
        entity.HasKey(c => c.Id);
        entity.Property(c => c.Slug).HasMaxLength(100).IsRequired();
        entity.HasIndex(c => c.Slug).IsUnique();
        entity.Property(c => c.Status).HasMaxLength(20).IsRequired();
        entity.Property(c => c.Revision).IsConcurrencyToken();
        entity.HasMany(c => c.Revisions).WithOne().HasForeignKey(c => c.CollectionId).OnDelete(DeleteBehavior.Cascade);
        entity.HasOne<EditorialCollectionRevision>().WithMany().HasForeignKey(c => c.DraftRevisionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<EditorialCollectionRevision>().WithMany().HasForeignKey(c => c.PublishedRevisionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(c => new { c.Status, c.UpdatedAtUtc });
    }
}
