using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Account.Application.Features.Newsletter;

namespace CoffeePeek.Account.Infrastructure.Newsletter;

public sealed class ResendNewsletterContacts : INewsletterContacts
{
    private readonly HttpClient http;

    public ResendNewsletterContacts(HttpClient client)
    {
        http = client;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CoffeePeek-Newsletter/1.0");
    }

    public async Task<Guid?> FindAsync(string email, CancellationToken ct)
    {
        using var lookup = await http.GetAsync($"contacts/{Uri.EscapeDataString(email)}", ct);
        return lookup.StatusCode == HttpStatusCode.NotFound ? null : await ReadIdAsync(lookup, ct);
    }

    public async Task<Guid> CreateAsync(string email, CancellationToken ct)
    {
        // No segment or subscription override. A concurrent create will be re-read on retry.
        using var create = await http.PostAsJsonAsync("contacts", new { email }, ct);
        return await ReadIdAsync(create, ct);
    }

    private static async Task<Guid> ReadIdAsync(HttpResponseMessage response, CancellationToken ct)
    {
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return body.ValueKind == JsonValueKind.Object && body.TryGetProperty("id", out var id)
            && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var result) && result != Guid.Empty
            ? result : throw new InvalidDataException("Invalid Resend contact id.");
    }

    public async Task<bool> IsDeliverableAsync(Guid contactId, string email, CancellationToken ct)
    {
        using var lookup = await http.GetAsync($"contacts/{contactId}", ct);
        if (lookup.StatusCode == HttpStatusCode.NotFound) return false;
        lookup.EnsureSuccessStatusCode();
        var body = await lookup.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("id", out var id) ||
            id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out var actual) || actual != contactId ||
            !body.TryGetProperty("email", out var address) || address.ValueKind != JsonValueKind.String ||
            !body.TryGetProperty("unsubscribed", out var muted) || muted.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("Incomplete Resend contact.");
        return !muted.GetBoolean() && string.Equals(email, address.GetString(), StringComparison.OrdinalIgnoreCase);
    }

    public async Task SetMembershipAsync(Guid contactId, Guid segmentId, bool member, CancellationToken ct)
    {
        var path = $"contacts/{contactId}/segments/{segmentId}";
        using var response = member ? await http.PostAsync(path, null, ct) : await http.DeleteAsync(path, ct);
        if (!member && response.StatusCode == HttpStatusCode.NotFound) return;
        response.EnsureSuccessStatusCode();
    }
}
