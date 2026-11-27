using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionPage<T>(T[] Items, int TotalItems, int TotalPages, int CurrentPage, int PageSize);
