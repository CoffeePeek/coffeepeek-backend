using CoffeePeek.Contract.Events.Leaderboards;

namespace CoffeePeek.Account.Infrastructure.Consumers;

/// <summary>Drains pre-retirement outbox messages without recording or awarding activity points.</summary>
public sealed class ActivityScoreChangedHandler
{
    public Task Handle(ActivityScoreChanged message, CancellationToken ct) => Task.CompletedTask;
}
