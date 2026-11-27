using System.ComponentModel.DataAnnotations;

namespace CoffeePeek.AccountService.Controllers.Contracts;

public sealed record UsernameSelectionRequest([property: Required] string Username);
