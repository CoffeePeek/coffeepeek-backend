using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeeShop.Moderation.Persistence.Configuration;
using CoffeeShop.Moderation.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.ModerationService.Tests;

public sealed class AdminUserEditActivityReaderTests
{
    [Fact]
    public async Task CountsActualAppliedRequestsBySubmitterNotModerator_RejectsFailedAndPending()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ModerationDbContext(new DbContextOptionsBuilder<ModerationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var author = Guid.NewGuid(); var moderator = Guid.NewGuid();
        ShopChangeRequest Request() => ShopChangeRequest.Create(Guid.NewGuid(), author, ShopChangeSection.Description, "{}");
        var applied = Request(); applied.Approve(moderator, DateTime.UtcNow);
        var duplicate = Request(); duplicate.Approve(moderator, DateTime.UtcNow);
        var approvedNotApplied = Request(); approvedNotApplied.Approve(moderator, DateTime.UtcNow);
        var failed = Request(); failed.Approve(moderator, DateTime.UtcNow); failed.MarkApplyFailed("failure", DateTime.UtcNow);
        var pending = Request();
        db.ShopChangeRequests.AddRange(applied, duplicate, approvedNotApplied, failed, pending); await db.SaveChangesAsync(ct);
        var rows = await new AdminUserEditActivityReader(db).ReadAsync([applied.Id, applied.Id, duplicate.Id, failed.Id, pending.Id], ct);
        var row = Assert.Single(rows); Assert.Equal(author, row.UserId); Assert.Equal(2, row.Edits);
        Assert.DoesNotContain(rows, r => r.UserId == moderator);
    }
}
