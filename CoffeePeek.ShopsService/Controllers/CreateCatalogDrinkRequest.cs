using System.ComponentModel.DataAnnotations;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>New catalog entry with a stable unique slug.</summary>
public record CreateCatalogDrinkRequest : UpdateCatalogDrinkRequest
{
    /// <summary>Immutable identifier; other is reserved.</summary>
    [Required, MaxLength(50)] public string Slug { get; init; } = null!;
}
