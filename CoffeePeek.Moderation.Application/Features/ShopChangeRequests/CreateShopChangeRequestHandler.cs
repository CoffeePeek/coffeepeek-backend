using System.Globalization;
using System.Net;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;
using ShopChangeSection = CoffeePeek.Contract.Enums.ShopChangeSection;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
public static class CreateShopChangeRequestHandler
{
    public static async Task<(Response<ShopChangeRequestDto>, ModerationSubmissionCreated?)> Handle(
        CreateShopChangeRequestCommand command,
        IShopChangeRequestRepository repository,
        IUnitOfWork unitOfWork,
        IMenuDrinkCatalog drinks,
        CancellationToken ct)
    {
        string json;
        CoffeeDrinkDefinitionDto[]? definitions;
        try
        {
            definitions = command.Section == ShopChangeSection.Menu ? await drinks.GetActiveAsync(ct) : null;
            json = ShopChangeRequestPayload.Serialize(command.Section, command.Payload, definitions);
        }
        catch (Exception ex) when (ex is ArgumentException or DomainException)
        {
            return (Response<ShopChangeRequestDto>.Error(HttpStatusCode.BadRequest, ex.Message), null);
        }

        var request = ShopChangeRequest.Create(command.ShopId, command.UserId, (DomainSection)command.Section, json);
        repository.Add(request);
        await unitOfWork.SaveChangesAsync(ct);
        return (Response<ShopChangeRequestDto>.Success(ShopChangeRequestPayload.Map(request)),
            new ModerationSubmissionCreated(ModerationSubmissionKind.ShopChange, request.Id, command.UserId,
                command.Section.ToString(), command.ShopId, Summary(command.Payload, definitions)));
    }

    // These are proposed totals at submission, not a diff or a copy of the user's payload.
    private static string Summary(ShopChangePayloadDto payload, CoffeeDrinkDefinitionDto[]? definitions) => payload switch
    {
        { OwnerEditorial: { } change } => EditorialSummary(change),
        { Menu: { } menu } => MenuSummary(menu, definitions ?? []),
        { Photos: { } photos } => $"Оставить фото: {photos.RetainedPhotoIds.Count} · Новых: {photos.NewPhotos.Count}",
        { RoasterIds: { } roasters } => $"Обжарщиков в предложенном списке: {roasters.Count}",
        { EquipmentIds: { } equipment } => $"Позиций в предложенном списке: {equipment.Count}",
        { TagIds: { } tags } => $"Тегов в предложенном списке: {tags.Count}",
        { BrewMethodIds: { } methods } => $"Способов в предложенном списке: {methods.Count}",
        { CoffeeShelf: { } shelf } => $"Фасовок на предложенной полке: {shelf.Items.Length}",
        { Contacts: { } contacts } => "Заполнено контактов: " +
            new[] { contacts.PhoneNumber, contacts.Email, contacts.SiteLink, contacts.InstagramLink }
                .Count(value => !string.IsNullOrWhiteSpace(value)),
        _ => string.IsNullOrWhiteSpace(payload.Description) ? "Убрать описание" : "Обновить описание"
    };

    private static string EditorialSummary(OwnerEditorialShopChange change)
    {
        var before = change.Baseline;
        var after = change.Proposed;
        var parts = new List<string>();
        if (before.CoffeeWave != after.CoffeeWave)
            parts.Add($"Волна: {before.CoffeeWave?.ToString() ?? "нет"} → {after.CoffeeWave?.ToString() ?? "нет"}");
        var added = after.TagIds.Except(before.TagIds).Count();
        var removed = before.TagIds.Except(after.TagIds).Count();
        if (added + removed > 0) parts.Add($"Теги: +{added}, −{removed}");
        return string.Join(" · ", parts);
    }

    private static string MenuSummary(ShopChangeMenuDto menu, CoffeeDrinkDefinitionDto[] definitions)
    {
        var available = menu.Items.Where(i => i.Availability == MenuItemAvailability.Present).ToArray();
        var absent = menu.Items.Count(i => i.Availability == MenuItemAvailability.Absent);
        var summary = $"В наличии по заявке: {available.Length}";
        if (absent > 0) summary += $" · Нет в наличии: {absent}";
        if (menu.NewPhotos.Count > 0) summary += $" · Новых фото: {menu.NewPhotos.Count}";
        foreach (var item in available.Take(2))
        {
            var name = definitions.FirstOrDefault(d =>
                string.Equals(d.Slug, item.Slug.Trim(), StringComparison.OrdinalIgnoreCase))?.NameRu;
            if (string.IsNullOrWhiteSpace(name) || item.Price is not { } price) continue;
            var amount = price.ToString("G29", CultureInfo.InvariantCulture).Replace('.', ',');
            summary += $" · {name} {amount} BYN";
        }
        return summary;
    }
}
