using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

/// <summary>The real Account schema next to the Shops one.</summary>
public sealed class DeletedAccountCleanupDatabase : LiveDatabase<AccountDbContext>
{
    protected override string Service => "account";
    protected override AccountDbContext Create(DbContextOptions<AccountDbContext> options, bool enabled) => new(options);
}
