using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Features.Shop.Menu;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Shared.Kernel;
using Moq;
using MapsterMapper;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public sealed class PublishedMenuRevisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidManualMenu_DoesNotCreateDraftOrSave(bool duplicate)
    {
        var ct = TestContext.Current.CancellationToken;
        var unit = new Mock<IUnitOfWork>(MockBehavior.Strict);
        var drinks = new Mock<IMenuDrinkCatalog>();
        drinks.Setup(x => x.GetActiveAsync(ct)).ReturnsAsync(
            [new("siphon", "Сифон", "Siphon", CoffeeDrinkCategory.Filter, 150)]);
        UpdateShopMenuItemRequest[] items = duplicate
            ? [new("siphon", MenuItemAvailability.Present, 5), new(" SIPHON ", MenuItemAvailability.Present, 6)]
            : [new("siphon", MenuItemAvailability.Present, 0)];
        {
            var shop = ModerationShop.Create("Cafe", Guid.NewGuid(), Guid.NewGuid(), null);
            var repo = new Mock<IModerationShopRepository>();
            repo.Setup(x => x.GetByIdAsync(shop.Id, ct)).ReturnsAsync(shop);
            var (response, outbound) = await UpdateModerationShopMenuHandler.Handle(
                new(shop.Id, items, false, Guid.NewGuid()), repo.Object, unit.Object, Mock.Of<IMapper>(), drinks.Object, ct);
            Assert.Equal(400, response.StatusCode);
            Assert.Null(outbound);
            Assert.Null(shop.Menu);
        }
        unit.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1L)]
    [InlineData(0L)]
    public async Task PublishedTarget_RequiresObservedRevisionBeforeDraftMutation_AndForwardsValidRevision(long? expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var unit = new Mock<IUnitOfWork>();
        var drinks = new Mock<IMenuDrinkCatalog>();
        drinks.Setup(x => x.GetActiveAsync(ct)).ReturnsAsync([]);
        var valid = expected >= 0;
        {
            var shop = ModerationShop.Create("Cafe", Guid.NewGuid(), Guid.NewGuid(), null);
            shop.AddShopId(Guid.NewGuid());
            var repo = new Mock<IModerationShopRepository>();
            repo.Setup(r => r.GetByIdAsync(shop.Id, ct)).ReturnsAsync(shop);
            var (response, outbound) = await UpdateModerationShopMenuHandler.Handle(
                new(shop.Id, [], false, Guid.NewGuid(), expected), repo.Object, unit.Object, Mock.Of<IMapper>(), drinks.Object, ct);
            Assert.Equal(valid, response.IsSuccess);
            Assert.Equal(valid, shop.Menu is not null);
            Assert.Equal(valid, outbound is not null);
            if (valid) Assert.Equal(expected, outbound!.ExpectedInputRevision);
            else Assert.Equal(400, response.StatusCode);
        }
        unit.Verify(u => u.SaveChangesAsync(ct), valid ? Times.Once : Times.Never);
    }
}
