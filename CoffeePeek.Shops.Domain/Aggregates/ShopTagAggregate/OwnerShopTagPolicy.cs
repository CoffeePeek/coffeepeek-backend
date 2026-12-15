namespace CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;

public static class OwnerShopTagPolicy
{
    // Allow only independently verifiable amenities. New or custom tags are editorial by default.
    public static bool IsFactual(Guid id) =>
        id == ShopTagIds.LaptopFriendly || id == ShopTagIds.PetFriendly
        || id == ShopTagIds.PourOver || id == ShopTagIds.ToGo;
}
