using CoffeePeek.Shared.Domain.Interfaces.Infrastructure;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Geocoding;
using CoffeePeek.Shops.Application.Features.Admin.Shops;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using CoffeePeek.Shops.Application.Observability;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using Microsoft.Extensions.Options;
using Wolverine;
using DomainCoffeeShop = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShop;

namespace CoffeePeek.Shops.Application.Features.Owner;

public static class UpdateOwnerCoffeeShopHandler
{
    public static async Task<Response<AdminPublishedShopDto>> Handle(
        UpdateOwnerCoffeeShopCommand command,
        ICoffeeShopRepository repository,
        IQueryCityRepository cities,
        IQueryEquipmentRepository equipment,
        IQueryCoffeeBeanRepository beans,
        IQueryRoasterRepository roasters,
        IQueryBrewMethodRepository brewMethods,
        IMessageBus bus,
        IOptions<MediaPublicUrlOptions> mediaOptions,
        IAddressGeocoder geocoder,
        CancellationToken ct,
        IQueryShopTagRepository tags)
    {
        var shop = await repository.GetByIdWithCatalogsForOwnerAsync(command.ShopId, command.OwnerUserId, ct);
        if (shop is null)
            throw new NotFoundException("Shop not found.");

        if (command.ExpectedRevision is null &&
            (command.PriceRange is not null || command.FactualTagIds is not null || command.Status is not null))
            throw new ValidationException("If-Match is required to update price, status, or factual tags.");

        if (command.ExpectedRevision is { } expectedRevision && expectedRevision != shop.ProfileRevision)
        {
            ShopsTelemetry.ProfileWriteConflict();
            throw new ConflictException("Shop profile changed; reload and retry.", statusCode: 409);
        }

        var details = command.PriceRange is { } price
            ? DomainCoffeeShop.ValidateDetails(command.Name, command.Description, (PriceRange)price)
            : DomainCoffeeShop.ValidateNameAndDescription(command.Name, command.Description);
        if (details.IsFailed)
            throw new ValidationException(details.Errors[0].Message);

        if (command.Status is { } status &&
            (shop.IsHidden || !IsOperational(shop.Status) || !IsOperational(status)))
            throw new ValidationException("Owners can only toggle temporary closure for visible, operating shops.");

        HashSet<Guid>? editable = null;
        HashSet<Guid>? selected = null;
        if (command.FactualTagIds is { } requested)
        {
            if (requested.Count > CoffeePeek.Shops.Domain.BusinessConstants.MaxShopTagsPerShop ||
                requested.Distinct().Count() != requested.Count)
                throw new ValidationException("Only distinct factual shop tag IDs are allowed here.");

            editable = (await tags.GetActiveAsync(ct))
                .Where(tag => OwnerShopTagPolicy.IsFactual(tag.Id, tag.Slug))
                .Select(tag => tag.Id).ToHashSet();
            selected = requested.ToHashSet();
            // A tab opened before a policy change cannot know about newly editable assignments.
            // The scope is a precondition only: the server always derives write permissions.
            if (command.FactualTagScopeIds is { } scope
                ? scope.Count != editable.Count || !editable.SetEquals(scope)
                : shop.ShopTags.Any(tag => editable.Contains(tag.TagId) && !selected.Contains(tag.TagId)
                    && !OwnerShopTagPolicy.IsLegacyFactual(tag.TagId)))
                throw new ConflictException("Shop tag catalog changed; reload and retry.", statusCode: 409);

            if (!selected.IsSubsetOf(editable))
                throw new ValidationException("One or more factual shop tags are unavailable.");
            if (shop.ShopTags.Count(tag => !editable.Contains(tag.TagId)) + selected.Count
                > CoffeePeek.Shops.Domain.BusinessConstants.MaxShopTagsPerShop)
                throw new ValidationException("Too many tags for this shop.");
        }

        var applied = await ShopProfileApplier.ApplyAsync(
            shop,
            new ShopProfilePatch(
                command.Location,
                new ShopContactsPatch(command.PhoneNumber, command.Email, command.SiteLink, command.InstagramLink),
                command.Schedules,
                command.Catalogs),
            cities, equipment, beans, roasters, brewMethods, geocoder, ct);
        if (applied.IsFailed)
            throw new ValidationException(applied.Errors[0].Message);

        shop.UpdateNameAndDescription(command.Name, command.Description);
        if (command.PriceRange is { } newPrice) shop.SetPriceRange((PriceRange)newPrice);
        if (command.Status is { } newStatus) shop.SetStatus(newStatus);
        if (editable is not null && selected is not null)
            shop.ReplaceTagSelection(editable, selected, command.OwnerUserId);
        shop.AdvanceProfileRevision();

        await bus.PublishAsync(new ShopProfileCacheInvalidationRequested(shop.Id));

        return Response<AdminPublishedShopDto>.Success(AdminPublishedShopMapper.Map(shop, mediaOptions.Value, forOwner: true));
    }

    private static bool IsOperational(CoffeeShopStatus status) =>
        status is CoffeeShopStatus.Active or CoffeeShopStatus.TemporarilyClosed;
}
