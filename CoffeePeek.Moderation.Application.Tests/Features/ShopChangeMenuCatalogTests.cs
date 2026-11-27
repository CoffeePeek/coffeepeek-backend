using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Features.Menu;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Domain.Aggregates.MenuDraftAggregate;
using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using Moq;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;
using ShopChangeSection = CoffeePeek.Contract.Enums.ShopChangeSection;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public sealed class ShopChangeMenuCatalogTests
{
    private static readonly CoffeeDrinkDefinitionDto[] Definitions =
        [new("siphon", "Сифон", "Siphon", CoffeeDrinkCategory.Filter, 150)];

    [Theory]
    [InlineData("siphon")]
    [InlineData(" SIPHON ")]
    public async Task Create_UsesActiveCatalogInsteadOfLegacySnapshot(string slug)
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = Catalog(ct);
        var repo = new Mock<IShopChangeRequestRepository>();
        var unit = new Mock<IUnitOfWork>();
        var (response, notification) = await CreateShopChangeRequestHandler.Handle(
            new(Guid.NewGuid(), ShopChangeSection.Menu, Payload(slug)) { UserId = Guid.NewGuid() },
            repo.Object, unit.Object, catalog.Object, ct);

        Assert.True(response.IsSuccess);
        Assert.NotNull(notification);
        Assert.Equal("siphon", Assert.Single(response.Data!.Payload.Menu!.Items).Slug);
        repo.Verify(x => x.Add(It.IsAny<ShopChangeRequest>()), Times.Once);
        unit.Verify(x => x.SaveChangesAsync(ct), Times.Once);
    }

    [Theory]
    [InlineData("missing", 5)]
    [InlineData("siphon", 0)]
    public async Task Create_InvalidMenuReturns400WithoutSavingOrPublishing(string slug, int price)
    {
        var ct = TestContext.Current.CancellationToken;
        var repo = new Mock<IShopChangeRequestRepository>(MockBehavior.Strict);
        var unit = new Mock<IUnitOfWork>(MockBehavior.Strict);
        var (response, notification) = await CreateShopChangeRequestHandler.Handle(
            new(Guid.NewGuid(), ShopChangeSection.Menu, Payload(slug, price)) { UserId = Guid.NewGuid() },
            repo.Object, unit.Object, Catalog(ct).Object, ct);

        Assert.False(response.IsSuccess);
        Assert.Equal(400, response.StatusCode);
        Assert.Null(notification);
        repo.VerifyNoOtherCalls();
        unit.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Update_DecidedRequestReturns409WithoutChangingPayload(bool approved)
    {
        var ct = TestContext.Current.CancellationToken;
        var request = ShopChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), DomainSection.Description,
            ShopChangeRequestPayload.Serialize(ShopChangeSection.Description, new(Description: "Original")));
        if (approved) request.Approve(Guid.NewGuid(), DateTime.UtcNow);
        else request.Reject(Guid.NewGuid(), "Rejected", DateTime.UtcNow);
        var original = request.PayloadJson;
        var repo = new Mock<IShopChangeRequestRepository>();
        repo.Setup(x => x.GetByIdAsync(request.Id, ct)).ReturnsAsync(request);
        var unit = new Mock<IUnitOfWork>(MockBehavior.Strict);
        var catalog = new Mock<IMenuDrinkCatalog>(MockBehavior.Strict);

        var response = await UpdateShopChangeRequestHandler.Handle(
            new(request.Id, ShopChangeSection.Menu, Payload("siphon"), Guid.NewGuid()),
            repo.Object, unit.Object, catalog.Object, ct);

        Assert.Equal(409, response.StatusCode);
        Assert.Equal(original, request.PayloadJson);
        unit.VerifyNoOtherCalls();
        catalog.VerifyNoOtherCalls();
    }

    [Fact]
    public void DynamicDraftDrink_RemainsVisibleWithItsCatalogMetadata()
    {
        var draft = MenuDraft.CreateEmpty();
        draft.ApplyManualItems(MenuDraftMapper.ToDraftItems(Payload("siphon").Menu!.Items, Definitions), DateTime.UtcNow);

        var dto = MenuDraftMapper.ToDto(draft, new MediaPublicUrlOptions());
        var drink = Assert.Single(dto!.Items.Where(x => x.Slug == "siphon"));
        Assert.Equal("Сифон", drink.NameRu);
        Assert.Equal(CoffeeDrinkCategory.Filter, drink.Category);
        Assert.Equal(5, drink.Price);
        Assert.Equal("siphon", Assert.Single(MenuDraftMapper.ToSnapshot(draft)!.Items).Slug);
    }

    private static ShopChangePayloadDto Payload(string slug, decimal price = 5) =>
        new(Menu: new([new(slug, MenuItemAvailability.Present, price)], [], [], 0));

    private static Mock<IMenuDrinkCatalog> Catalog(CancellationToken ct)
    {
        var catalog = new Mock<IMenuDrinkCatalog>();
        catalog.Setup(x => x.GetActiveAsync(ct)).ReturnsAsync(Definitions);
        return catalog;
    }
}
