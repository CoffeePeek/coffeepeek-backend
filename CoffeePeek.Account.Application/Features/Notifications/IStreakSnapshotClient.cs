using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Account.Application.Features.Notifications;

public interface IStreakSnapshotClient
{
    Task<CheckInStreakDto> ReadAsync(Guid userId, string timeZone, CancellationToken ct);
}
