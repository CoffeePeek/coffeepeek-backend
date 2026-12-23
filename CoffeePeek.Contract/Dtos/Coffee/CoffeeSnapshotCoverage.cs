using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.PublicAddresses;

namespace CoffeePeek.Contract.Dtos.Coffee;

public sealed class CoffeeSnapshotCoverage
{
    public int? ExpectedProducts { get; set; }
    public int? DiscoveredProducts { get; set; }

    // Omit the default to preserve payload hashes for previously applied snapshots.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PaginationVerified { get; set; }
}
