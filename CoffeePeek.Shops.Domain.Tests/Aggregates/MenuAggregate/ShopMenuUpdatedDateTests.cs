using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;

namespace CoffeePeek.Shops.Domain.Tests.Aggregates.MenuAggregate;

public sealed class ShopMenuUpdatedDateTests
{
    private static readonly DateTime Earlier = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Latte = Guid.NewGuid();

    [Fact]
    public void NewMenu_HasNoDateUntilContentIsAdded() =>
        Assert.Null(ShopMenu.Create(Guid.NewGuid()).UpdatedAtUtc);

    [Fact]
    public void OcrLifecycleWithoutNewContent_KeepsDate()
    {
        var menu = MenuWithParsedLatte();

        menu.QueueOcrJob(menu.Photos.ToArray(), DateTime.UtcNow);
        menu.MarkParseRunning();
        menu.MarkParseFailed("provider failed");
        menu.MarkParsePending();
        menu.MergeParsedItems([Parsed(7)], "[]", null, null);

        Assert.Equal(Earlier, menu.UpdatedAtUtc);
    }

    [Fact]
    public void RepeatedPhotos_KeepDate()
    {
        var menu = MenuWithParsedLatte();

        menu.AddPhotos([Photo("menu/1")]);

        Assert.Equal(Earlier, menu.UpdatedAtUtc);
    }

    [Theory]
    [InlineData("parsed-price")]
    [InlineData("manual-price")]
    [InlineData("add-photo")]
    [InlineData("remove-photo")]
    [InlineData("approved-change")]
    public void ContentChange_AdvancesDate(string change)
    {
        var menu = MenuWithParsedLatte();

        switch (change)
        {
            case "parsed-price": menu.MergeParsedItems([Parsed(8)], null, null, null); break;
            case "manual-price": menu.ApplyManualItem(Latte, MenuItemAvailability.Present, 8, null); break;
            case "add-photo": menu.AddPhotos([Photo("menu/2")]); break;
            case "remove-photo": menu.RemovePhotos([menu.Photos.Single().Id]); break;
            case "approved-change": menu.ApplyApprovedManualSnapshot([], Guid.NewGuid()); break;
        }

        Assert.True(menu.UpdatedAtUtc > Earlier);
    }

    private static ShopMenu MenuWithParsedLatte()
    {
        var menu = ShopMenu.Create(Guid.NewGuid());
        menu.MergeParsedItems([Parsed(7)], null, null, null);
        menu.AddPhotos([Photo("menu/1")]);
        menu.UpdatedAtUtc = Earlier;
        return menu;
    }

    private static ShopMenuItem Parsed(decimal price) =>
        ShopMenuItem.Create(Latte, MenuItemAvailability.Present, price, MenuItemSource.Parsed);

    private static ShopMenuPhoto Photo(string key) => ShopMenuPhoto.Create("menu.jpg", "image/jpeg", key, 100);
}
