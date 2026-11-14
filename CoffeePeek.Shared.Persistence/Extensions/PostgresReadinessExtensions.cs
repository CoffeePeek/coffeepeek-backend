using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CoffeePeek.Shared.Persistence.Extensions;

public static class PostgresReadinessExtensions
{
    public static void AddPostgresReadiness<TDbContext>(this WebApplicationBuilder builder)
        where TDbContext : DbContext
    {
        builder.Services.AddHealthChecks().AddCheck<PostgresReadinessCheck<TDbContext>>(
            "postgres", tags: ["ready"], timeout: TimeSpan.FromSeconds(2));
    }
}
