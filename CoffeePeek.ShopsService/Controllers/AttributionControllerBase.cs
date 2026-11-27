using System.Globalization;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.ShopsService.Middleware;
using Microsoft.AspNetCore.Mvc;
namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Common attribution transport validation and safe response handling.</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(8192)]
[TypeFilter(typeof(AttributionExceptionFilter))]
[ProducesErrorResponseType(typeof(ErrorResponse))]
public abstract class AttributionControllerBase(IUserContext user) : ControllerBase
{
    /// <summary>Verified actor of an authenticated request.</summary>
    protected Guid ActorId => user.GetUserIdOrThrow();
    /// <summary>Read the verified actor and validate replay headers.</summary>
    protected AttributionCall Call()
    {
        var values = Request.Headers["Idempotency-Key"];
        if (values.Count != 1 || !Guid.TryParse(values[0], out var key) || key == Guid.Empty)
            throw new AttributionException("A single UUID Idempotency-Key is required.");
        return new(user.GetUserId(), key, ObserverToken());
    }
    /// <summary>Read one bounded observer credential.</summary>
    protected string? ObserverToken()
    {
        var values = Request.Headers["X-Attribution-Observer"];
        if (values.Count > 1 || values.ToString().Length > 4096)
            throw new AttributionException("Invalid observer header.");
        return values.Count == 0 ? null : values.ToString();
    }
    /// <summary>Require a quoted positive If-Match revision.</summary>
    protected long ExpectedRevision()
    {
        var values = Request.Headers.IfMatch;
        var value = values.ToString();
        if (values.Count != 1 || value.Length < 3 || value[0] != '"' || value[^1] != '"' || !long.TryParse(value.AsSpan(1, value.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var revision) || revision < 1)
            throw new AttributionException("A quoted numeric If-Match revision is required.");
        return revision;
    }
    /// <summary>Return the contracted resource envelope.</summary>
    protected IActionResult Result<T>(AttributionResult<T> result, string? location = null)
    {
        if (result.StatusCode == 201 && location is not null)
            Response.Headers.Location = location;
        return StatusCode(result.StatusCode, Response<T>.Success(result.Data));
    }
    /// <summary>Return a resource with its current ETag.</summary>
    protected IActionResult Versioned<T>(T data, long revision)
    {
        Response.Headers.ETag = "\"" + revision + "\"";
        return Ok(Response<T>.Success(data));
    }
}
