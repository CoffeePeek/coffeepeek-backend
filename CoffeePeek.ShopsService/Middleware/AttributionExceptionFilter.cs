using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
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
        // The rule is source text and attribution messages are constants; other messages can quote a request.
        logger.LogWarning("Attribution operation {Operation} rejected with {ErrorCode} and {StatusCode}: {Reason}",
            Operation(context.ActionDescriptor), code, status, attribution?.Rule ?? attribution?.Message ?? error.GetType().Name);
        context.Result = new ObjectResult(new ErrorResponse(message, code) { StatusCode = status }) { StatusCode = status };
        context.ExceptionHandled = true;
    }
    /// <summary>The body did not match the contract, so no command was created. Field names are logged without values.</summary>
    public static void LogInvalidModel(ActionContext context)
    {
        var fields = context.ModelState.Where(e => e.Value?.Errors.Count > 0).Take(5)
            .Select(e => e.Key.Length > 64 ? e.Key[..64] : e.Key);
        context.HttpContext.RequestServices.GetRequiredService<ILogger<AttributionExceptionFilter>>()
            .LogWarning("Attribution operation {Operation} rejected with {ErrorCode} and {StatusCode}: invalid fields {Fields}",
                Operation(context.ActionDescriptor), "VALIDATION_FAILED", 400, string.Join(", ", fields));
    }
    private static string? Operation(ActionDescriptor action) => (action as ControllerActionDescriptor)?.ActionName;
}
