using CoffeePeek.Account.Infrastructure.Consumers;
using CoffeePeek.Contract.Events;

namespace CoffeePeek.Account.Infrastructure.Tests.Consumers;

public sealed class UserPhotoUploadedHandlerTests
{
    [Fact]
    public async Task LegacyPresignEventsAreAcknowledgedEvenWhenReplayed()
    {
        var owner = Guid.NewGuid();
        var first = new PhotoUploadedEvent(Guid.NewGuid(), "older-key", "avatar.png", "image/png", 128,
            "User", owner, DateTime.UtcNow.AddSeconds(-1));
        var second = first with { PhotoId = Guid.NewGuid(), StorageKey = "newer-key", UploadedAt = DateTime.UtcNow };

        await UserPhotoUploadedHandler.Handle(second);
        await UserPhotoUploadedHandler.Handle(first);
        await UserPhotoUploadedHandler.Handle(first);
    }
}
