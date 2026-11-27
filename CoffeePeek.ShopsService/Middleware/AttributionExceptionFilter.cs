using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
namespace CoffeePeek.ShopsService.Middleware;
/// <summary>Contract failures never include exception bodies, credentials or another account's ID.</summary>
public sealed class AttributionExceptionFilter(ILogger<AttributionExceptionFilter> logger) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not BaseException error)
            return;
        var status = error.StatusCode ?? 400;
        var attribution = error as AttributionException;
        var code = attribution?.ErrorCode ?? (status == 404 ? "RESOURCE_NOT_FOUND" : status >= 500 ? "DEPENDENCY_UNAVAILABLE" : "VALIDATION_FAILED");
        var message = attribution?.Message ?? "Attribution dependency rejected the request.";
        logger.LogWarning("Attribution operation rejected with {ErrorCode} and {StatusCode}", code, status);
        context.Result = new ObjectResult(new ErrorResponse(message, code) { StatusCode = status }) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}
