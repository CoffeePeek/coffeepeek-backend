namespace CoffeePeek.Account.Application.Features.Analytics;

public interface IAnalyticsPreferenceStore
{
    Task<AnalyticsPreference> GetAsync(Guid accountId, CancellationToken ct);
    Task<AnalyticsPreference> SetAsync(Guid accountId, bool enabled, bool onlyIfUnset, CancellationToken ct);
}
