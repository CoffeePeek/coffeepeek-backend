using CoffeePeek.Shops.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Shops.Persistance.Configuration;

public sealed class DeletedAccountConfiguration : IEntityTypeConfiguration<DeletedAccount>
{
    public void Configure(EntityTypeBuilder<DeletedAccount> entity)
    {
        entity.ToTable("DeletedAccounts");
        entity.HasKey(a => a.UserId);
        entity.Property(a => a.UserId).ValueGeneratedNever();
    }
}
