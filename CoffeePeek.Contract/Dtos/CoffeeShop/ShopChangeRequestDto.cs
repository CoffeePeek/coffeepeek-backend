using System.Text.Json.Serialization;
using CoffeePeek.Contract.Enums;

namespace CoffeePeek.Contract.Dtos.CoffeeShop;

public record ShopChangeRequestDto(
    Guid Id,
    Guid ShopId,
    Guid SubmittedByUserId,
    ShopChangeSection Section,
    ShopChangePayloadDto Payload,
    ModerationStatus Status,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAtUtc,
    string? RejectionReason,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MenuReviewToken { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MenuPriceCorrectionDto[]? MenuCorrections { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsApplying => Section == ShopChangeSection.CoffeeShelf && Status == ModerationStatus.Pending && ReviewedAtUtc != null;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShopSlug { get; init; }
}
