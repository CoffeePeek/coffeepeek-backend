using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CoffeePeek.AccountService.Controllers.Contracts;

public sealed record SetNewsletterPreferenceRequest(
    [property: JsonRequired] bool Enabled,
    [property: JsonRequired] [Required, StringLength(64, MinimumLength = 64)] string Revision);
