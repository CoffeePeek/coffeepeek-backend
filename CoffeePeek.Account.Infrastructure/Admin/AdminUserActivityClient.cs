using System.Globalization;
using System.Net.Http.Json;
using CoffeePeek.Account.Application.Features.Admin.Users;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Infrastructure.Options;
using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Admin;

public sealed class AdminUserActivityClient(IHttpClientFactory factory, IOptions<AdminStatsOptions> options,
    IOptions<GatewayAuthOptions> auth) : IAdminUserActivityClient
{
    public Task<AdminUserActivitySnapshot> GetAsync(AdminUserActivityPeriod period, CancellationToken ct) =>
        ReadAsync("/internal/admin/user-activity", period, ct);

    public Task<AdminUserActivitySnapshot> GetPublicAsync(AdminUserActivityPeriod period, CancellationToken ct) =>
        ReadAsync("/internal/admin/user-activity/public", period, ct);

    private async Task<AdminUserActivitySnapshot> ReadAsync(string sourcePath, AdminUserActivityPeriod period, CancellationToken ct)
    {
        try
        {
            var shopsBase = BaseUrl(options.Value.ShopsServiceUrl, AppResources.ShopsService);
            var moderationBase = BaseUrl(options.Value.ModerationServiceUrl, AppResources.ModerationService);
            var query = "?toUtc=" + Format(period.EffectiveEndUtc)
                + (period.EffectiveStartUtc is { } start ? "&fromUtc=" + Format(start) : "");
            using var sourceRequest = new HttpRequestMessage(HttpMethod.Get, shopsBase + sourcePath + query);
            var source = await SendAsync<AdminUserActivitySourceDto>(sourceRequest, ct);
            if (source.Users is null || source.AppliedEditIds is null || source.PublishedRoasterIds is null || source.Users.Any(x => x.UserId == Guid.Empty
                || x.HomeCheckIns < 0 || x.ShopCheckIns < 0 || x.AddedShops < 0)
                || source.Users.Select(x => x.UserId).Distinct().Count() != source.Users.Length
                || source.AppliedEditIds.Contains(Guid.Empty) || source.PublishedRoasterIds.Contains(Guid.Empty)) throw new InvalidOperationException("Invalid activity source response.");
            var rows = source.Users.ToDictionary(x => x.UserId,
                x => new AdminUserActivityCounts(x.HomeCheckIns, x.ShopCheckIns, x.AddedShops));
            var ids = source.AppliedEditIds.Distinct().ToArray();
            // Resolve authors only for proven, actually applied edits. Empty input still checks source availability.
            var batches = ids.Length == 0 ? new[] { Array.Empty<Guid>() } : ids.Chunk(1000).ToArray();
            foreach (var batch in batches)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, moderationBase + "/internal/admin/user-activity/edits")
                    { Content = JsonContent.Create(new AdminUserActivityEditsRequest(batch)) };
                var edits = await SendAsync<AdminUserActivityCountsDto[]>(request, ct);
                if (edits.Any(x => x.UserId == Guid.Empty || x.Edits < 0)
                    || edits.Select(x => x.UserId).Distinct().Count() != edits.Length)
                    throw new InvalidOperationException("Invalid edit activity response.");
                foreach (var edit in edits)
                {
                    var existing = rows.GetValueOrDefault(edit.UserId) ?? new AdminUserActivityCounts();
                    rows[edit.UserId] = existing with { Edits = checked(existing.Edits + edit.Edits) };
                }
            }
            return new(rows, source.PublishedRoasterIds.Distinct().ToArray());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            throw new ServiceUnavailableException("User activity statistics are unavailable. Retry the request.", ex);
        }
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        request.AddGatewayAuthHeader(auth.Value.SecretKey);
        using var response = await factory.CreateClient("admin-user-activity").SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new InvalidOperationException("Empty activity response.");
    }

    private static string Format(DateTime value) => Uri.EscapeDataString(value.ToString("O", CultureInfo.InvariantCulture));
    private static string BaseUrl(string? configured, string service) => string.IsNullOrWhiteSpace(configured) ? "http://" + service : configured.TrimEnd('/');
}
