using System.Threading.Channels;
using CoffeePeek.Contract.Events.Photo;

namespace CoffeePeek.MediaService.Tests;

public sealed class CoffeeCutoutOutboxProbe(Func<CoffeeCutoutCompletedEvent, Task<bool>> observe)
{
    public Channel<bool> Results { get; } = Channel.CreateUnbounded<bool>();
    public async Task ReceiveAsync(CoffeeCutoutCompletedEvent message) => await Results.Writer.WriteAsync(await observe(message));
}
