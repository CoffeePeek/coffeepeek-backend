using CoffeePeek.Shared.Kernel.Exceptions;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Safe attribution failure without tokens, request bodies or another account's identity.</summary>
public sealed class AttributionException(string message, int statusCode = 400, string errorCode = "VALIDATION_FAILED",
    string? rule = null) : BaseException(message, errorCode, statusCode)
{
    /// <summary>The source text of the failed check, for logs only. It never contains request values.</summary>
    public string? Rule { get; } = rule;
}
