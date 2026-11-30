using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
namespace CoffeePeek.ShopsService.Filters;

public sealed class EditorialCollectionExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not EditorialCollectionException error) return;
        context.Result = new ObjectResult(new ErrorResponse(error.Message, error.ErrorCode) {
            StatusCode = error.StatusCode,
            Data = error.CurrentRevision.HasValue ? new { revision = error.CurrentRevision.Value } : null
        }) { StatusCode = error.StatusCode ?? 400 };
        context.ExceptionHandled = true;
    }
}
