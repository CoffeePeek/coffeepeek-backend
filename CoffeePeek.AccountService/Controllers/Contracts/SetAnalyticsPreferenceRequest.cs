using System.Text.Json.Serialization;

namespace CoffeePeek.AccountService.Controllers.Contracts;

public sealed record SetAnalyticsPreferenceRequest([property: JsonRequired] Guid AccountId, [property: JsonRequired] bool Enabled, bool OnlyIfUnset = false);
