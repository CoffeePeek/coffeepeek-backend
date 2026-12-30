using CoffeePeek.Account.Domain.Entities.UserAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Account.Persistence.Configuration;

public sealed class UserContributionCreditConfiguration : IEntityTypeConfiguration<UserContributionCredit>
{
    public void Configure(EntityTypeBuilder<UserContributionCredit> builder)
    {
        builder.ToTable("UserContributionCredits");
        builder.HasKey(x => new { x.Kind, x.EntityId });
        builder.HasIndex(x => x.UserId);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
