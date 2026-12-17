namespace CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;

public static class OwnerShopTagPolicy
{
    // The full set that legacy clients could replace before the catalog expansion.
    public static bool IsLegacyFactual(Guid id) =>
        id == ShopTagIds.LaptopFriendly || id == ShopTagIds.PetFriendly
        || id == ShopTagIds.PourOver || id == ShopTagIds.ToGo;

    // For non-seeded offerings use the immutable catalog key, never PublicSlug or a display label.
    // Both spellings of plant milk exist in the clients. Unknown tags remain editorial.
    public static bool IsFactual(Guid id, string slug) =>
        IsLegacyFactual(id) || id == ShopTagIds.Roastery || id == ShopTagIds.Bakery
        || (id != ShopTagIds.Specialty && id != ShopTagIds.QuietWork && slug.Replace('_', '-') is
            "beans-for-sale" or "decaf" or "plan-based-milk" or "plant-based-milk"
            or "outside-seating" or "breakfasts" or "confectionery" or "vegan" or "gluten-free");
}
