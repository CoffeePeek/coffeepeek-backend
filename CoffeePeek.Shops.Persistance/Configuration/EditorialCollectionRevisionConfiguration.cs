using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class EditorialCollectionRevisionConfiguration : IEntityTypeConfiguration<EditorialCollectionRevision>
{
    public void Configure(EntityTypeBuilder<EditorialCollectionRevision> entity)
    {
        entity.ToTable("EditorialCollectionRevisions", t => {
            t.HasCheckConstraint("CK_EditorialCollectionRevisions_Scope", "(\"Scope\" = 'Global' AND \"CityId\" IS NULL) OR (\"Scope\" = 'City' AND \"CityId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_EditorialCollectionRevisions_Order", "\"SortOrder\" >= 0 AND \"SortOrder\" <= 100000");
        });
        entity.HasKey(c => c.Id);
        entity.HasIndex(c => new { c.CollectionId, c.Number }).IsUnique();
        entity.HasIndex(c => c.CoverPhotoId);
        entity.Property(c => c.TitleRu).HasMaxLength(100).IsRequired();
        entity.Property(c => c.TitleBe).HasMaxLength(100);
        entity.Property(c => c.DescriptionRu).HasMaxLength(1000);
        entity.Property(c => c.DescriptionBe).HasMaxLength(1000);
        entity.Property(c => c.Scope).HasMaxLength(10).IsRequired();
        entity.Property(c => c.CoverStorageKey).HasMaxLength(255);
        entity.Property(c => c.CoverContentType).HasMaxLength(100);
        entity.HasMany(c => c.Items).WithOne().HasForeignKey(c => c.RevisionId).OnDelete(DeleteBehavior.Cascade);
    }
}
