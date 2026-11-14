using CoffeePeek.Contract.Events;

namespace CoffeePeek.Account.Infrastructure.Consumers;

public class UserPhotoUploadedHandler
{
    // Retain the subscription to drain notifications from older Media releases.
    // These messages describe URL issuance. Avatar selection requires confirmation.
    public static Task Handle(PhotoUploadedEvent message) => Task.CompletedTask;
}
