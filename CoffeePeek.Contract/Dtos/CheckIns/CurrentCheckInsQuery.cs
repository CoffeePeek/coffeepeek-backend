using System.ComponentModel.DataAnnotations;
using CoffeePeek.Contract.Enums;

namespace CoffeePeek.Contract.Dtos.CheckIns;

public sealed record CurrentCheckInsQuery(
    [Range(1, int.MaxValue)] int Page = 1,
    [Range(1, 100)] int PageSize = 20,
    CheckInCurrentState? CurrentState = null,
    [StringLength(100)] string? Search = null,
    Guid? UserId = null);
