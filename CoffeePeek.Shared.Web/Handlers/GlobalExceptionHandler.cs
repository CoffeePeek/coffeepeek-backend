using CoffeePeek.Shared.Kernel.ErrorCodes;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Shared.Web.Handlers;

public class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IWebHostEnvironment environment) 
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var traceId = httpContext.TraceIdentifier;
        var statusCode = GetStatusCode(exception);

        if (httpContext.RequestAborted.IsCancellationRequested && exception is OperationCanceledException or IOException)
        {
            MarkClientClosed(httpContext);
            return true;
        }

        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Request failed with {StatusCode}. TraceId: {TraceId}",
                statusCode, traceId);
            httpContext.Items["CoffeePeek.ExceptionLogged"] = true;
        }
        // Preserve the original server error above even if the caller has disconnected.
        if (httpContext.RequestAborted.IsCancellationRequested)
        {
            MarkClientClosed(httpContext);
            return true;
        }
        var errorCode = GetErrorCode(exception);
        var fieldErrors = (exception as ValidationException)?.Errors;

        ErrorResponse errorResponse;

#if DEBUG
        errorResponse = new ErrorResponse(GetSafeMessage(exception), errorCode, fieldErrors)
        {
            StackTrace = exception.StackTrace,
            InnerException = exception.InnerException?.Message
        };
#else
        errorResponse = new ErrorResponse(GetSafeMessage(exception), errorCode, fieldErrors);
#endif
        httpContext.Response.StatusCode = statusCode;
        
        try
        {
            await httpContext.Response.WriteAsJsonAsync(errorResponse, cancellationToken);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException &&
                                   httpContext.RequestAborted.IsCancellationRequested)
        {
            // The client can disconnect between the check above and the response write.
            MarkClientClosed(httpContext);
        }

        return true;
    }

    private static void MarkClientClosed(HttpContext context)
    {
        if (!context.Response.HasStarted)
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
    }

    private static int GetStatusCode(Exception exception) => exception switch
    {
        BadHttpRequestException badRequest => badRequest.StatusCode,
        BaseException { StatusCode: not null } be => be.StatusCode.Value,
        NotFoundException => StatusCodes.Status404NotFound,
        UnauthorizedException or UnauthorizedAccessException => StatusCodes.Status401Unauthorized,
        ValidationException or DomainException => StatusCodes.Status400BadRequest,
        ConflictException => StatusCodes.Status409Conflict,
        DatabaseException or ServiceUnavailableException => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError
    };

    private static string GetErrorCode(Exception exception) =>
        (exception as BaseException)?.ErrorCode ?? exception switch
        {
            BadHttpRequestException { StatusCode: StatusCodes.Status408RequestTimeout } => CommonErrorCodes.RequestTimeout,
            BadHttpRequestException => CommonErrorCodes.ValidationFailed,
            NotFoundException => CommonErrorCodes.NotFound,
            UnauthorizedException or UnauthorizedAccessException => CommonErrorCodes.Unauthorized,
            ValidationException => CommonErrorCodes.ValidationFailed,
            DomainException => CommonErrorCodes.ValidationFailed,
            ConflictException => CommonErrorCodes.Conflict,
            DatabaseException or ServiceUnavailableException => CommonErrorCodes.ServiceUnavailable,
            _ => CommonErrorCodes.InternalError
        };

    private string GetSafeMessage(Exception exception) => exception switch
    {
        BaseException be => be.Message,
        _ when environment.IsDevelopment() => exception.Message,
        BadHttpRequestException { StatusCode: StatusCodes.Status408RequestTimeout } => "The request body was not received in time.",
        BadHttpRequestException => "Invalid HTTP request.",
        _ => "An unexpected error occurred."
    };
}
