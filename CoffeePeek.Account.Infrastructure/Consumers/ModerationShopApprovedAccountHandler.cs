using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events.Moderation;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Account.Infrastructure.Consumers;

public class ModerationShopApprovedAccountHandler(
    IUserContributionStore contributions,
    ILogger<ModerationShopApprovedAccountHandler> logger)
{
    public async Task Handle(ModerationShopApprovedEvent message, CancellationToken ct)
    {
        if (message.UserId is not { } userId)
        {
            logger.LogDebug("ModerationShopApprovedEvent has no submitting user; statistics unchanged");
            return;
        }

        if (!await contributions.CreditAsync(UserContributionKind.ApprovedShop, userId, message.Shop.Id, ct))
            throw new InvalidOperationException("User not found");
    }
}
