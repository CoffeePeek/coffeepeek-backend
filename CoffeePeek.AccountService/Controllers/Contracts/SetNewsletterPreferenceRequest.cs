using System.Text.Json.Serialization;

namespace CoffeePeek.AccountService.Controllers.Contracts;

public sealed record SetNewsletterPreferenceRequest([property: JsonRequired] bool Enabled);
