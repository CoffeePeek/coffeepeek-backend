using System;
using System.Linq;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public class CheckInGalleryTrackingTests
{
    [Fact]
    public void ReplacementMarksRemovedPhotosDeletedNewMediaIdsAddedAndRetainsExistingRows()
    {
        // Change tracking only: no connection is opened and no database or storage is written.
        var options = new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql("Host=localhost;Database=not_opened").Options;
        using var db = new ShopsDbContext(options);
        var entry = CheckIn.CreateUnified(Guid.NewGuid(), Guid.NewGuid(), "author", "note", null, DateTime.UtcNow);
        var first = new CheckInPhoto("first.jpg", "image/jpeg", "first", 10, entry.UserId);
        var kept = new CheckInPhoto("kept.jpg", "image/jpeg", "kept", 10, entry.UserId, 1);
        entry.AddPhotos([first, kept]);
        db.Attach(entry);
        var added = new CheckInPhoto("new.jpg", "image/jpeg", "new", 10, entry.UserId);
        entry.ReplaceGalleryPhotos([kept, added]);
        db.ChangeTracker.DetectChanges();
        Assert.Equal(EntityState.Deleted, db.Entry(first).State);
        Assert.Equal(EntityState.Added, db.Entry(added).State);
        Assert.Equal(EntityState.Modified, db.Entry(kept).State);
        Assert.Equal(0, kept.SortIndex);
        Assert.Equal(entry.Id, added.CanonicalCheckInId);
        Assert.True(db.Entry(entry).Property(p => p.RowVersion).IsModified);
        Assert.True(db.Entry(entry).Property(p => p.RowVersion).Metadata.IsConcurrencyToken);
    }
}
