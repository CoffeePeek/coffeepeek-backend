using CoffeePeek.Moderation.Application.Features.Shop.Menu;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Shared.Kernel;
using Moq;
using MapsterMapper;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public sealed class PublishedMenuRevisionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(-1L)]
    [InlineData(0L)]
    public async Task PublishedTarget_RequiresObservedRevisionBeforeDraftMutation_AndForwardsValidRevision(long? expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var unit = new Mock<IUnitOfWork>();
        var valid = expected >= 0;
        {
            var shop = ModerationShop.Create("Cafe", Guid.NewGuid(), Guid.NewGuid(), null);
            shop.AddShopId(Guid.NewGuid());
            var repo = new Mock<IModerationShopRepository>();
            repo.Setup(r => r.GetByIdAsync(shop.Id, ct)).ReturnsAsync(shop);
            var (response, outbound) = await UpdateModerationShopMenuHandler.Handle(
                new(shop.Id, [], false, Guid.NewGuid(), expected), repo.Object, unit.Object, Mock.Of<IMapper>(), ct);
            Assert.Equal(valid, response.IsSuccess);
            Assert.Equal(valid, shop.Menu is not null);
            Assert.Equal(valid, outbound is not null);
            if (valid) Assert.Equal(expected, outbound!.ExpectedInputRevision);
            else Assert.Equal(400, response.StatusCode);
        }
        unit.Verify(u => u.SaveChangesAsync(ct), valid ? Times.Once : Times.Never);
    }
}
