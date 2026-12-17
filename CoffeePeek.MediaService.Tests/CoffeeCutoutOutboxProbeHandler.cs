using CoffeePeek.Contract.Events.Photo;

namespace CoffeePeek.MediaService.Tests;

public static class CoffeeCutoutOutboxProbeHandler
{
    public static Task Handle(CoffeeCutoutCompletedEvent message, CoffeeCutoutOutboxProbe probe) => probe.ReceiveAsync(message);
}
