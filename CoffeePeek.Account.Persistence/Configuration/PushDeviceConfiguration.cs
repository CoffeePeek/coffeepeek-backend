using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoffeePeek.Account.Persistence.Configuration;

public sealed class PushDeviceConfiguration : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Token).HasMaxLength(4096);
        b.Property(x => x.TokenHash).HasMaxLength(64);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.StreakNextAtUtc);
        b.Property(x => x.StreakPlatform).HasMaxLength(10);
        b.Property(x => x.StreakTimeZone).HasMaxLength(100);
        b.Property(x => x.StreakLanguage).HasMaxLength(20);
        b.Property(x => x.StreakStartToken).HasMaxLength(512);
        b.Property(x => x.StreakActivityToken).HasMaxLength(512);
        b.Property(x => x.StreakActivityDate).HasMaxLength(10);
        b.Property(x => x.StreakLastDay).HasMaxLength(10);
        b.Property(x => x.StreakStartedActivityDay).HasMaxLength(10);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
