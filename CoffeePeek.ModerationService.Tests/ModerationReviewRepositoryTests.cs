using CoffeePeek.Moderation.Domain.Entities;
using CoffeeShop.Moderation.Persistence.Configuration;
using CoffeeShop.Moderation.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ModerationReview = CoffeePeek.Moderation.Domain.Aggregates.ModerationReviewAggregate.ModerationReview;

namespace CoffeePeek.ModerationService.Tests;

public class ModerationReviewRepositoryTests
{
    [Fact]
    public async Task GetById_LoadsReviewPhotos()
    {
        var options = new DbContextOptionsBuilder<ModerationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var userId = Guid.NewGuid();
        var review = ModerationReview.CreateCheckInSnapshot(Guid.NewGuid(), 1,
            userId, Guid.NewGuid(), "user", "A complete check-in comment",
            4, 4, 4, null, DateTime.UtcNow,
            [
                PhotoMetadata.CreateCheckInPhoto(Guid.NewGuid(), 0, "a.jpg", "image/jpeg", "a.jpg", 10, userId),
                PhotoMetadata.CreateCheckInPhoto(Guid.NewGuid(), 1, "b.jpg", "image/jpeg", "b.jpg", 20, userId)
            ]);

        await using (var seed = new ModerationDbContext(options))
        {
            seed.ModerationReviews.Add(review);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var db = new ModerationDbContext(options);
        var loaded = await new ModerationReviewRepository(db).GetById(review.Id, TestContext.Current.CancellationToken);

        loaded!.ReviewPhotos.Select(p => p.StorageKey).Should().BeEquivalentTo("a.jpg", "b.jpg");
    }

    [Fact]
    public async Task MatchingRevisionsDoesNotReturnAnotherCheckInsRevision()
    {
        var options = new DbContextOptionsBuilder<ModerationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var ct = TestContext.Current.CancellationToken;
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var author = Guid.NewGuid();
        var shop = Guid.NewGuid();
        var old = Snapshot(first, 1);
        var current = Snapshot(first, 2);
        var other = Snapshot(second, 1);
        await using (var seed = new ModerationDbContext(options))
        {
            seed.ModerationReviews.AddRange(old, current, other);
            await seed.SaveChangesAsync(ct);
        }

        await using var db = new ModerationDbContext(options);
        var revisions = new Dictionary<Guid, int> { [first] = 2, [second] = 1 };
        var snapshots = await new QueryModerationReviewRepository(db).GetMatchingRevisionsAsync(revisions, ct);
        snapshots.Select(snapshot => snapshot.Id).Should().BeEquivalentTo(new[] { current.Id, other.Id });

        ModerationReview Snapshot(Guid id, int revision) =>
            ModerationReview.CreateCheckInSnapshot(id, revision, author, shop, "Author", "Text",
                4, 4, 4, null, DateTime.UtcNow, []);
    }
}
