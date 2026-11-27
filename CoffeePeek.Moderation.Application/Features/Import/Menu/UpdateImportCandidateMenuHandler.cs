using CoffeePeek.Contract.Dtos;
using CoffeePeek.Contract.Dtos.Import;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Events.Menu;
using CoffeePeek.Moderation.Application.Features.Menu;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Domain.Aggregates.ShopImportCandidateAggregate;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Moderation.Application.Features.Import.Menu;

public static class UpdateImportCandidateMenuHandler
{
    public static async Task<(Response<ShopImportCandidateDto>, ApplyShopMenuSnapshotEvent?)> Handle(
        UpdateImportCandidateMenuCommand command,
        IShopImportCandidateRepository repository,
        IUnitOfWork unitOfWork,
        IOptions<MediaPublicUrlOptions> mediaOptions,
        IMenuDrinkCatalog drinks,
        CancellationToken ct)
    {
        var candidate = await repository.GetByIdAsync(command.CandidateId, ct);
        if (candidate is null)
            return (Response<ShopImportCandidateDto>.Error(System.Net.HttpStatusCode.NotFound, "Import candidate not found."), null);
        if (candidate.ResultingShopId.HasValue && command.ExpectedInputRevision is null or < 0)
            return (Response<ShopImportCandidateDto>.Error(System.Net.HttpStatusCode.BadRequest,
                "Published menu update requires ExpectedInputRevision from the current published menu."), null);

        try
        {
            candidate.ReplaceMenuItems(MenuDraftMapper.ToDraftItems(command.Items, await drinks.GetActiveAsync(ct)), DateTime.UtcNow);
        }
        catch (DomainException ex)
        {
            return (Response<ShopImportCandidateDto>.Error(System.Net.HttpStatusCode.BadRequest, ex.Message), null);
        }
        await unitOfWork.SaveChangesAsync(ct);

        ApplyShopMenuSnapshotEvent? outbound = null;
        if (candidate.ResultingShopId is { } shopId && MenuDraftMapper.ToSnapshot(candidate.Menu) is { } snapshot)
            outbound = new ApplyShopMenuSnapshotEvent(shopId, snapshot, command.ApplySuggestedPriceRange, command.UserId, command.ExpectedInputRevision);

        return (
            Response<ShopImportCandidateDto>.Success(ShopImportCandidateMapper.ToDto(candidate, mediaOptions.Value)),
            outbound);
    }
}
