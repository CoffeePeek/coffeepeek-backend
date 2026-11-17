using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;
using Visibility = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckInVisibility;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class CurrentCheckInsReaderTests
{
    [Fact]
    public async Task DeletedCheckInsAreFilteredBeforePagingAndPrivateCheckInsStayHidden()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var authorId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var moderatorId = Guid.NewGuid();
        var moderated = Create(Visibility.Public);
        var historical = Create(Visibility.Public);
        var pending = Create(Visibility.Public);
        var privateDraft = Create(Visibility.Private);
        moderated.DeleteByModerator(moderatorId, "  Duplicate  ");
        historical.Delete();
        privateDraft.Delete();
        db.CheckIns.AddRange(moderated, historical, pending, privateDraft);
        await db.SaveChangesAsync(ct);

        var reader = new CurrentCheckInsReader(db);
        var page = await reader.GetPageAsync(new CurrentCheckInsQuery(PageSize: 1, CurrentState: CheckInCurrentState.Deleted), ct);
        Assert.Equal(2, page.TotalItems);
        Assert.Equal(2, page.TotalPages);
        var second = await reader.GetPageAsync(new CurrentCheckInsQuery(Page: 2, PageSize: 1, CurrentState: CheckInCurrentState.Deleted), ct);
        var items = page.Items.Concat(second.Items).ToArray();
        var removed = Assert.Single(items, item => item.CheckInId == moderated.Id);
        Assert.Equal(moderatorId, removed.DeletedByModeratorId);
        Assert.Equal("Duplicate", removed.DeletionReason);
        Assert.Equal(CheckInCurrentState.Deleted, removed.CurrentState);
        Assert.NotNull(removed.DeletedAtUtc);
        Assert.Null(Assert.Single(items, item => item.CheckInId == historical.Id).DeletionReason);

        var queue = await reader.GetPageAsync(new CurrentCheckInsQuery(CurrentState: CheckInCurrentState.Pending), ct);
        Assert.Equal(1, queue.TotalItems);
        Assert.Equal(pending.Id, Assert.Single(queue.Items).CheckInId);
        var all = await reader.GetPageAsync(new CurrentCheckInsQuery(), ct);
        Assert.Equal(3, all.TotalItems);
        Assert.DoesNotContain(all.Items, item => item.CheckInId == privateDraft.Id);

        CheckIn Create(Visibility visibility) =>
            CheckIn.CreateUnified(authorId, shopId, "author", "visit", null, DateTime.UtcNow, visibility);
    }
}
