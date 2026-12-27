using CoffeePeek.Account.Domain.Entities.AccountDeletionRequestAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Account.Persistence.Configuration;

public class AccountDeletionReceiptConfiguration : IEntityTypeConfiguration<AccountDeletionReceipt>
{
    public void Configure(EntityTypeBuilder<AccountDeletionReceipt> builder)
    {
        builder.HasKey(x => x.TokenHash);
        builder.Property(x => x.TokenHash).HasMaxLength(64);
        builder.HasIndex(x => x.KeepUntilUtc);
    }
}
