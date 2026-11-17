using System.ComponentModel.DataAnnotations;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;

namespace CoffeePeek.ShopsService.Controllers;

public sealed record RemoveCheckInByModeratorRequest(
    [Required, StringLength(CheckIn.MaxDeletionReasonLength)] string Reason,
    [Range(1, int.MaxValue)] int ExpectedRevision);
