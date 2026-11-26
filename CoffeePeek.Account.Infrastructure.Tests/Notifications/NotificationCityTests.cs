using System.Text.Json;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.Account.Infrastructure.Notifications;
using CoffeePeek.Account.Infrastructure.Tests.Persistence;
using CoffeePeek.Account.Persistence.Notifications;
using CoffeePeek.Contract.Events.Shops;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class NotificationCityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CityChangesAndOlderPreferenceAndDeviceWritesPreserveIndependentSettings()
    {
        await using var db = ProfileSocialStoreTests.Db();
        var alice = ProfileSocialStoreTests.NewUser("CityAlice");
        var bob = ProfileSocialStoreTests.NewUser("CityBob");
        db.Users.AddRange(alice, bob); await db.SaveChangesAsync(Ct);
        var store = new PushNotificationStore(db, TimeProvider.System);
        await store.SetPushEnabledAsync(alice.Id, false, Ct);
        await store.SetPreferencesAsync(alice.Id, new(false, true, false), Ct);
        var city = Guid.NewGuid();
        await store.SetCityAsync(alice.Id, city, Ct);
        await store.SetCityAsync(alice.Id, city, Ct);
        var row = await db.NotificationPreferences.SingleAsync(Ct);
        Assert.Equal(city, row.CityId);
        Assert.False(row.PushEnabled); Assert.False(row.Moderation); Assert.True(row.Inactivity); Assert.False(row.Custom);
        await store.SetPreferencesAsync(alice.Id, new(), Ct);
        await store.RegisterDeviceAsync(alice.Id, Guid.NewGuid(), "city-test-token", Ct);
        Assert.Equal(city, row.CityId);
        Assert.False(row.PushEnabled);
        await store.SetCityAsync(bob.Id, Guid.NewGuid(), Ct);
        await store.SetCityAsync(alice.Id, null, Ct);
        Assert.Null(row.CityId);
        Assert.NotNull((await db.NotificationPreferences.SingleAsync(p => p.UserId == bob.Id, Ct)).CityId);
    }

    [Fact]
    public async Task CityWritesRejectEmptyIdentityAndInactiveOrMissingAccounts()
    {
        await using var db = ProfileSocialStoreTests.Db();
        var blocked = ProfileSocialStoreTests.NewUser("BlockedCity"); blocked.SetBlocked(true);
        var deleted = ProfileSocialStoreTests.NewUser("DeletedCity"); deleted.SetSoftDelete();
        db.Users.AddRange(blocked, deleted); await db.SaveChangesAsync(Ct);
        var store = new PushNotificationStore(db, TimeProvider.System);
        await Assert.ThrowsAsync<ValidationException>(() => store.SetCityAsync(Guid.NewGuid(), Guid.Empty, Ct));
        foreach (var userId in new[] { blocked.Id, deleted.Id, Guid.NewGuid() })
            await Assert.ThrowsAsync<NotFoundException>(() => store.SetCityAsync(userId, Guid.NewGuid(), Ct));
        Assert.Empty(db.NotificationPreferences);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangingOrClearingCitySkipsQueuedNewShopAndKeepsHistoryAndOtherCategories(bool clear)
    {
        await using var db = ProfileSocialStoreTests.Db();
        var user = ProfileSocialStoreTests.NewUser("QueuedCity");
        db.Users.Add(user); await db.SaveChangesAsync(Ct);
        var store = new PushNotificationStore(db, TimeProvider.System);
        var city = Guid.NewGuid();
        await store.SetCityAsync(user.Id, city, Ct);
        await store.RegisterDeviceAsync(user.Id, Guid.NewGuid(), "queued-city-token", Ct);
        await store.QueueNewShopBatchAsync(Guid.NewGuid(), "Cafe", DateTime.UtcNow, null, Ct, city);
        await store.SetCityAsync(user.Id, clear ? null : Guid.NewGuid(), Ct);
        Assert.Null(await store.ClaimAsync(Ct));
        Assert.Equal("Skipped", (await db.PushDeliveries.SingleAsync(Ct)).Outcome);
        Assert.Equal("NewShop", Assert.Single((await store.GetInboxAsync(user.Id, null, 30, Ct)).Items).Type);
        var custom = NewShop(user.Id, null); custom.Category = PushNotificationCategory.Custom;
        await store.EnqueueAsync(custom, Ct);
        Assert.Equal(custom.Id, (await store.ClaimAsync(Ct))?.Notification.Id);
    }

    [Fact]
    public async Task LegacyPublicationAndStoredQueueWithoutCityNeverUseGlobalAudience()
    {
        await using var db = ProfileSocialStoreTests.Db();
        var user = ProfileSocialStoreTests.NewUser("LegacyCity");
        db.Users.Add(user); await db.SaveChangesAsync(Ct);
        var store = new PushNotificationStore(db, TimeProvider.System);
        var city = Guid.NewGuid();
        await store.SetCityAsync(user.Id, city, Ct);
        await store.RegisterDeviceAsync(user.Id, Guid.NewGuid(), "legacy-city-token", Ct);
        var json = JsonSerializer.Serialize(new { ShopId = Guid.NewGuid(), Name = "Legacy", PublishedAtUtc = DateTime.UtcNow });
        var legacy = JsonSerializer.Deserialize<ShopPublished>(json)!;
        var batch = ShopPublishedHandler.Handle(legacy);
        Assert.Null(batch.CityId);
        Assert.Null(await new NewShopNotificationBatchHandler(store).Handle(batch, Ct));
        Assert.Null(await store.QueueNewShopBatchAsync(Guid.NewGuid(), "Empty", DateTime.UtcNow, null, Ct, Guid.Empty));
        Assert.Empty(db.PushNotifications);
        var current = ShopPublishedHandler.Handle(new ShopPublished(Guid.NewGuid(), "Cafe", DateTime.UtcNow, city));
        Assert.Null(await new NewShopNotificationBatchHandler(store).Handle(current, Ct));
        (await db.PushNotifications.SingleAsync(Ct)).CityId = null; // Existing pre-migration queue row.
        await db.SaveChangesAsync(Ct);
        Assert.Null(await store.ClaimAsync(Ct));
        Assert.Equal("Skipped", (await db.PushDeliveries.SingleAsync(Ct)).Outcome);
    }

    [Fact]
    public async Task EnqueueRechecksCityBeforeSavingNotificationOrDevices()
    {
        await using var db = ProfileSocialStoreTests.Db();
        var user = ProfileSocialStoreTests.NewUser("RecheckedCity");
        db.Users.Add(user); await db.SaveChangesAsync(Ct);
        var store = new PushNotificationStore(db, TimeProvider.System);
        var city = Guid.NewGuid();
        await store.SetCityAsync(user.Id, city, Ct);
        await store.RegisterDeviceAsync(user.Id, Guid.NewGuid(), "rechecked-city-token", Ct);
        await store.EnqueueAsync(NewShop(user.Id, Guid.NewGuid()), Ct);
        await store.EnqueueAsync(NewShop(user.Id, null), Ct);
        Assert.Empty(db.PushNotifications); Assert.Empty(db.PushDeliveries);
        await store.EnqueueAsync(NewShop(user.Id, city), Ct);
        Assert.Single(db.PushNotifications); Assert.Single(db.PushDeliveries);
    }

    [Fact]
    public void PublishedCityReachesTheDurableBatch()
    {
        var publication = new ShopPublished(Guid.NewGuid(), "Cafe", DateTime.UtcNow, Guid.NewGuid());
        var batch = ShopPublishedHandler.Handle(publication);
        Assert.Equal(publication.CityId, batch.CityId);
        Assert.Equal(publication.ShopId, batch.ShopId);
        Assert.Null(batch.AfterUserId);
    }

    private static PushNotification NewShop(Guid userId, Guid? cityId) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, Category = PushNotificationCategory.NewShop,
        Title = "Cafe", Body = "New cafe", EntityType = "Shop", EntityId = Guid.NewGuid(), CityId = cityId,
        CreatedAtUtc = DateTime.UtcNow, ExpiresAtUtc = DateTime.UtcNow.AddDays(7)
    };
}
