using System.Text.Json;
using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Infrastructure.Newsletter;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.AccountService.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/v1/webhooks/resend/newsletter")]
public sealed class NewsletterWebhookController(IOptions<NewsletterOptions> options,
    INewsletterSync sync, TimeProvider time) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(65536)]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        if (!options.Value.Enabled) return NotFound();
        var h = Request.Headers;
        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, ct);
        var raw = body.ToArray();
        if (!ResendWebhookVerifier.Verify(options.Value.WebhookSecret, h["svix-id"].ToString(),
                h["svix-timestamp"].ToString(), h["svix-signature"].ToString(), raw, time.GetUtcNow()))
            return Unauthorized();

        JsonElement evt;
        try { evt = JsonSerializer.Deserialize<JsonElement>(raw); }
        catch (JsonException) { return BadRequest(); }
        if (evt.ValueKind != JsonValueKind.Object || !evt.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String) return BadRequest();
        if (type.GetString() is not ("contact.updated" or "contact.deleted")) return NoContent();
        if (!evt.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return BadRequest();
        if (type.GetString() == "contact.updated" &&
            (!data.TryGetProperty("unsubscribed", out var flag) || flag.ValueKind != JsonValueKind.True))
            return NoContent();
        if (!evt.TryGetProperty("created_at", out var at) || at.ValueKind != JsonValueKind.String ||
            !at.TryGetDateTimeOffset(out var occurredAt) || !data.TryGetProperty("id", out var id) ||
            id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out var contactId) ||
            !data.TryGetProperty("email", out var email) || email.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(email.GetString())) return BadRequest();

        await sync.SuppressAsync(contactId, email.GetString()!, occurredAt, ct);
        return NoContent();
    }
}
