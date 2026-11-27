using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Moq;
using ShopChangeSection = CoffeePeek.Contract.Enums.ShopChangeSection;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public sealed class ShopChangeMenuCatalogTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveDynamicDrink_IsSavedWithCanonicalSlugAndOriginalMenuValues(bool update)
    {
        var fixture = new RequestWrite();
        fixture.Catalog.Setup(x => x.GetActiveSlugsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(["espresso", "siphon"]);
        var response = await fixture.SaveAsync(update, Menu(" SIPHON "), TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccess);
        var menu = response.Data!.Payload.Menu!;
        Assert.Equal("siphon", Assert.Single(menu.Items).Slug);
        Assert.Equal(5m, menu.Items[0].Price);
        Assert.Equal(7, menu.ExpectedInputRevision);
        Assert.Equal(fixture.RetainedPhoto, Assert.Single(menu.RetainedPhotoIds));
        fixture.Unit.Verify(x => x.SaveChangesAsync(TestContext.Current.CancellationToken), Times.Once);
    }

    [Theory]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    [InlineData(false, "inactive")]
    [InlineData(true, "inactive")]
    public async Task UnknownOrInactiveDrink_IsRejectedBeforeAnyMutation(bool update, string slug)
    {
        var fixture = new RequestWrite();
        fixture.Catalog.Setup(x => x.GetActiveSlugsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(["espresso"]);
        var before = fixture.Existing.PayloadJson;
        var response = await fixture.SaveAsync(update, Menu(slug), TestContext.Current.CancellationToken);
        Assert.False(response.IsSuccess);
        Assert.Equal(400, response.StatusCode);
        Assert.Equal(before, fixture.Existing.PayloadJson);
        fixture.AssertNoWrite();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogFailure_DoesNotTurnIntoAcceptanceOrMutation(bool update)
    {
        var fixture = new RequestWrite();
        fixture.Catalog.Setup(x => x.GetActiveSlugsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("catalog unavailable"));
        var before = fixture.Existing.PayloadJson;
        await Assert.ThrowsAsync<HttpRequestException>(() => fixture.SaveAsync(update, Menu("siphon"), TestContext.Current.CancellationToken));
        Assert.Equal(before, fixture.Existing.PayloadJson);
        fixture.AssertNoWrite();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogCancellation_PropagatesBeforeAnyMutation(bool update)
    {
        var fixture = new RequestWrite();
        fixture.Catalog.Setup(x => x.GetActiveSlugsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(TestContext.Current.CancellationToken));
        var before = fixture.Existing.PayloadJson;
        await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.SaveAsync(update, Menu("siphon"), TestContext.Current.CancellationToken));
        Assert.Equal(before, fixture.Existing.PayloadJson);
        fixture.AssertNoWrite();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonMenuChange_DoesNotReadMenuCatalog(bool update)
    {
        var fixture = new RequestWrite();
        var response = await fixture.SaveAsync(update, new(Description: "New description"), TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccess);
        fixture.Catalog.Verify(x => x.GetActiveSlugsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidPrice_IsRejectedBeforeCatalogReadAndMutation(bool update)
    {
        var fixture = new RequestWrite();
        var payload = Menu("siphon");
        payload = payload with { Menu = payload.Menu! with { Items = [new("siphon", MenuItemAvailability.Present, 0)] } };
        await Assert.ThrowsAsync<DomainException>(() => fixture.SaveAsync(update, payload, TestContext.Current.CancellationToken));
        fixture.Catalog.Verify(x => x.GetActiveSlugsAsync(It.IsAny<CancellationToken>()), Times.Never);
        fixture.AssertNoWrite();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalDuplicates_AreRejectedBeforeMutation(bool update)
    {
        var fixture = new RequestWrite();
        fixture.Catalog.Setup(x => x.GetActiveSlugsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(["siphon"]);
        var payload = Menu("siphon");
        payload = payload with { Menu = payload.Menu! with { Items = [new("siphon", MenuItemAvailability.Present, 5),
            new(" SIPHON ", MenuItemAvailability.Present, 5)] } };
        var response = await fixture.SaveAsync(update, payload, TestContext.Current.CancellationToken);
        Assert.False(response.IsSuccess);
        Assert.Equal(400, response.StatusCode);
        fixture.AssertNoWrite();
    }

    private static ShopChangePayloadDto Menu(string slug) => new(Menu: new(
        [new UpdateShopMenuItemRequest(slug, MenuItemAvailability.Present, 5m)], [RequestWrite.PhotoId], [], 7));

    private sealed class RequestWrite
    {
        public static readonly Guid PhotoId = Guid.NewGuid();
        public Guid RetainedPhoto => PhotoId;
        public Mock<IShopChangeRequestRepository> Repository { get; } = new();
        public Mock<IUnitOfWork> Unit { get; } = new();
        public Mock<IActiveMenuDrinkCatalog> Catalog { get; } = new(MockBehavior.Strict);
        public ShopChangeRequest Existing { get; } = ShopChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), DomainSection.Description, "{\"description\":\"Old\"}");

        public RequestWrite() => Repository.Setup(x => x.GetByIdAsync(Existing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Existing);

        public async Task<Response<ShopChangeRequestDto>> SaveAsync(bool update, ShopChangePayloadDto payload, CancellationToken ct)
        {
            var section = payload.Menu is null ? ShopChangeSection.Description : ShopChangeSection.Menu;
            if (update)
                return await UpdateShopChangeRequestHandler.Handle(new(Existing.Id, section, payload, Guid.NewGuid()),
                    Repository.Object, Unit.Object, Catalog.Object, ct);
            var (response, _) = await CreateShopChangeRequestHandler.Handle(
                new(Existing.ShopId, section, payload) { UserId = Existing.SubmittedByUserId },
                Repository.Object, Unit.Object, Catalog.Object, ct);
            return response;
        }

        public void AssertNoWrite()
        {
            Repository.Verify(x => x.Add(It.IsAny<ShopChangeRequest>()), Times.Never);
            Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
