using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Account.Application.Features.Notifications;

public interface IStreakPushSender
{
    Task<StreakSendResult> SendAsync(StreakDueDevice device, StreakStage stage, CheckInStreakDto streak, CancellationToken ct);
}
