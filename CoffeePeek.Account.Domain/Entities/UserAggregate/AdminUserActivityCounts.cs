namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public sealed record AdminUserActivityCounts(int HomeCheckIns = 0, int ShopCheckIns = 0,
    int AddedShops = 0, int AddedRoasters = 0, int Edits = 0)
{
    public int Value(string sortBy) => sortBy switch
    {
        "homeCheckIns" => HomeCheckIns,
        "shopCheckIns" => ShopCheckIns,
        "addedShops" => AddedShops,
        "addedRoasters" => AddedRoasters,
        "edits" => Edits,
        _ => throw new ArgumentOutOfRangeException(nameof(sortBy))
    };
}
