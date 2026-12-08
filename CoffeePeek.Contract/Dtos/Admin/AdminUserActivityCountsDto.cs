namespace CoffeePeek.Contract.Dtos.Admin;

public sealed record AdminUserActivityCountsDto(Guid UserId, int HomeCheckIns = 0, int ShopCheckIns = 0,
    int AddedShops = 0, int AddedRoasters = 0, int Edits = 0);
