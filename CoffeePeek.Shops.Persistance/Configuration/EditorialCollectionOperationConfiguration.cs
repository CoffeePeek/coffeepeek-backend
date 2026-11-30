using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class EditorialCollectionOperationConfiguration : IEntityTypeConfiguration<EditorialCollectionOperation>
{
    public void Configure(EntityTypeBuilder<EditorialCollectionOperation> entity)
    {
        entity.ToTable("EditorialCollectionOperations");
        entity.HasKey(c => new { c.ActorId, c.RequestId });
        entity.Property(c => c.Fingerprint).HasMaxLength(64).IsRequired();
        entity.Property(c => c.ResponseJson).HasColumnType("jsonb").IsRequired();
        entity.HasIndex(c => c.CollectionId);
        entity.HasOne<EditorialCollection>().WithMany().HasForeignKey(c => c.CollectionId).OnDelete(DeleteBehavior.Restrict);
    }
}
