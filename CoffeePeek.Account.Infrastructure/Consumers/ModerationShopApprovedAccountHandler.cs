using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Shared.Kernel;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Account.Infrastructure.Consumers;

public class ModerationShopApprovedAccountHandler(
    IUserRepository userRepository,
    IUnitOfWork unitOfWork,
    ILogger<ModerationShopApprovedAccountHandler> logger)
{
    public async Task Handle(ModerationShopApprovedEvent message, CancellationToken ct)
    {
        if (message.UserId is null)
        {
            logger.LogDebug("ModerationShopApprovedEvent has no submitting user; statistics unchanged");
            return;
        }

        var user = await userRepository.GetById(message.UserId.Value, ct)
                   ?? throw new InvalidOperationException("User not found");

        user.Statistics.IncrementAddedShops();

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Updated shop approval statistics for user {UserId}; count is {AddedShopsCount}",
            message.UserId, user.Statistics.AddedShopsCount);
    }
}
