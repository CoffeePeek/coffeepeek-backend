namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>V1 retention periods are policy constants; only scheduling and bounded work size are configurable.</summary>
public sealed class AttributionRetentionOptions
{
    public bool Enabled { get; set; } = true;
    public int PollMinutes { get; set; } = 60;
    public int BatchSize { get; set; } = 500;
    public int MaxBatchesPerCycle { get; set; } = 20;
}
