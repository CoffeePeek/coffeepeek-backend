using CoffeePeek.Contract.Events.Menu;
using CoffeePeek.Moderation.Application.Features.Menu;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Aggregates.MenuDraftAggregate;
using CoffeePeek.Shared.Kernel;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Moderation.Infrastructure.Consumers;

public class MenuParsedEventHandler(
    IModerationShopRepository moderationShopRepository,
    IUnitOfWork unitOfWork,
    ILogger<MenuParsedEventHandler> logger)
{
    public async Task Handle(MenuParsedEvent message, CancellationToken ct)
    {
        MenuDraft? menu;
        switch (message.SourceKind)
        {
            case MenuParseSourceKind.ModerationShop:
                var shop = await moderationShopRepository.GetByIdAsync(message.SourceId, ct);
                menu = shop?.Menu;
                break;
            default:
                return;
        }

        if (menu is null || !menu.ApplyParseResult(message.Success, message.Error,
                message.SuggestedPriceRange is null ? null : (int)message.SuggestedPriceRange.Value,
                MenuDraftMapper.ToDraftItems(message.Items), MenuDraftMapper.ToDraftUnmatched(message.Unmatched),
                message.CapturedAtUtc, message.ParseRequestId))
        {
            logger.LogInformation("Skipping stale menu parse result for {Kind} {SourceId}", message.SourceKind, message.SourceId);
            return;
        }

        await unitOfWork.SaveChangesAsync(ct);
    }
}
