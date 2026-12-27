using CoffeePeek.Contract.Dtos;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Moderation.Application.Features.Shop.Menu;
using CoffeePeek.Moderation.Application.Mapper;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using Moq;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public sealed class MenuPhotoAttachmentTests
{
    private static readonly UploadedPhotoDto First = new("menu.png", "image/png", "menus/1", 4321), Second = new("back.webp", "image/webp", "menus/2", 55);
    private readonly ModerationShop _shop = ModerationShop.Create("Cafe", null, Guid.NewGuid(), null);

    [Fact]
    public async Task RepeatedAttachment_StartsOneParse()
    {
        var started = await Attach(First);
        Assert.NotNull(started);
        Assert.Null(await Attach(First));
        Assert.Equal(started.ParseRequestId, _shop.Menu!.ParseRequestId);

        // The parse replaces every recognised drink, so a new photo sends the whole menu again.
        var withNew = await Attach(First, Second);
        Assert.Equal(["menus/1", "menus/2"], withNew!.Photos.Select(x => x.StorageKey));
        Assert.NotEqual(started.ParseRequestId, withNew.ParseRequestId);
    }

    [Fact]
    public async Task ApprovedShop_CarriesTheFilesAsTheyWereUploaded()
    {
        await Attach(First, Second);
        var dto = MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions()).Map<ShopDto>(_shop);
        Assert.Equal([new ShopMenuPhotoSnapshot("menu.png", "image/png", "menus/1", 4321), new("back.webp", "image/webp", "menus/2", 55)], dto.MenuFiles);
        Assert.Equal(2, dto.Menu!.Photos.Count);
    }

    private async Task<CoffeePeek.Contract.Events.Menu.ParseMenuRequestedEvent?> Attach(params UploadedPhotoDto[] photos)
    {
        var shops = new Mock<IModerationShopRepository>();
        shops.Setup(x => x.GetByIdAsync(_shop.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_shop);
        return (await AttachModerationShopMenuPhotosHandler.Handle(new(_shop.Id, photos, Guid.NewGuid()), shops.Object,
            Mock.Of<IUnitOfWork>(), MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions()), TestContext.Current.CancellationToken)).Item2;
    }
}
