using System.ComponentModel.DataAnnotations;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Editable catalog fields; set IsActive to false to retire a choice.</summary>
public record UpdateCatalogDrinkRequest
{
    /// <summary>Russian display name.</summary>
    [Required, MaxLength(100)] public string NameRu { get; init; } = null!;
    /// <summary>English display name.</summary>
    [Required, MaxLength(100)] public string NameEn { get; init; } = null!;
    /// <summary>Espresso (1) or filter (2).</summary>
    public CoffeeDrinkCategory Category { get; init; }
    /// <summary>Comma-separated matching aliases for menu recognition.</summary>
    [Required(AllowEmptyStrings = true), MaxLength(500)] public string Aliases { get; init; } = string.Empty;
    /// <summary>Nonnegative display order.</summary>
    [Range(0, int.MaxValue)] public int SortOrder { get; init; }
    /// <summary>Whether users can select this drink for new entries.</summary>
    public bool IsActive { get; init; } = true;
}
