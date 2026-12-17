using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.CoffeeShop;

public sealed record OwnerEditorialShopState(
    [property: JsonRequired] int? CoffeeWave,
    [property: JsonRequired] IReadOnlyList<Guid> TagIds)
{
    internal bool IsValid() => CoffeeWave is null or >= 1 and <= 4
        && TagIds is { Count: <= 100 }
        && TagIds.All(id => id != Guid.Empty)
        && TagIds.Distinct().Count() == TagIds.Count;
}

public sealed record OwnerEditorialShopChange(OwnerEditorialShopState Baseline, OwnerEditorialShopState Proposed)
{
    public bool IsValid() => Baseline is not null && Proposed is not null && Baseline.IsValid() && Proposed.IsValid()
        && (Baseline.CoffeeWave != Proposed.CoffeeWave || !Baseline.TagIds.ToHashSet().SetEquals(Proposed.TagIds));
}
