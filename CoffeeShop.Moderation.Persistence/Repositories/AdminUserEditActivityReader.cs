using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Domain.Common.Enums;
using CoffeeShop.Moderation.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Moderation.Persistence.Repositories;

public sealed class AdminUserEditActivityReader(ModerationDbContext db) : IAdminUserEditActivityReader
{
    public Task<AdminUserActivityCountsDto[]> ReadAsync(Guid[] appliedRequestIds, CancellationToken ct) =>
        db.ShopChangeRequests.AsNoTracking()
            .Where(c => appliedRequestIds.Contains(c.Id) && c.Status == ModerationStatus.Approved)
            .GroupBy(c => c.SubmittedByUserId)
            .Select(g => new AdminUserActivityCountsDto(g.Key, 0, 0, 0, 0, g.Count())).ToArrayAsync(ct);
}
