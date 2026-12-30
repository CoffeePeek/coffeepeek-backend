using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class AuthorNameVersionConfiguration : IEntityTypeConfiguration<AuthorNameVersion>
{
    public void Configure(EntityTypeBuilder<AuthorNameVersion> entity)
    {
        entity.ToTable("AuthorNameVersions");
        entity.HasKey(v => v.UserId);
        entity.Property(v => v.UserId).ValueGeneratedNever();
    }
}
