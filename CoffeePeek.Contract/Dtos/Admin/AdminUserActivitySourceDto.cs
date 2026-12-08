namespace CoffeePeek.Contract.Dtos.Admin;

public sealed record AdminUserActivitySourceDto(AdminUserActivityCountsDto[] Users, Guid[] AppliedEditIds, Guid[] PublishedRoasterIds);
