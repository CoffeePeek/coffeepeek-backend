namespace CoffeePeek.Account.Application.Features.Analytics;

// An enabled default is a product setting, not evidence of explicit consent.
public sealed record AnalyticsPreference(Guid AccountId, bool Enabled, DateTime? UpdatedAtUtc);
