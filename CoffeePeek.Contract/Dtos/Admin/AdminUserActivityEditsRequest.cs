using System.ComponentModel.DataAnnotations;

namespace CoffeePeek.Contract.Dtos.Admin;

public sealed record AdminUserActivityEditsRequest([Required, MaxLength(1000)] Guid[] RequestIds);
