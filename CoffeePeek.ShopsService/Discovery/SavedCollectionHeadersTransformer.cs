using CoffeePeek.ShopsService.Controllers;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CoffeePeek.ShopsService.Discovery;

internal sealed class SavedCollectionHeadersTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken ct)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action ||
            action.ControllerTypeInfo.AsType() != typeof(SavedCollectionsController))
            return Task.CompletedTask;

        if (action.MethodInfo.Name == nameof(SavedCollectionsController.Create) &&
            operation.Responses?.TryGetValue("201", out var created) == true && created is OpenApiResponse createdResponse)
        {
            createdResponse.Headers ??= new Dictionary<string, IOpenApiHeader>();
            createdResponse.Headers["Location"] = new OpenApiHeader
            {
                Description = "URL of the saved collection.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri-reference" }
            };
        }
        if (action.MethodInfo.Name == nameof(SavedCollectionsController.SetMembership) &&
            operation.Responses?.TryGetValue("200", out var updated) == true && updated is OpenApiResponse updatedResponse)
        {
            updatedResponse.Headers ??= new Dictionary<string, IOpenApiHeader>();
            updatedResponse.Headers[SavedCollectionsController.IsFavoriteHeader] =
                BooleanHeader("Whether the place is a favorite after the update.");
            updatedResponse.Headers[SavedCollectionsController.MembershipChangedHeader] =
                BooleanHeader("Whether the update changed membership in any saved collection.");
        }
        return Task.CompletedTask;
    }

    private static OpenApiHeader BooleanHeader(string description) => new()
    {
        Description = description,
        Schema = new OpenApiSchema { Type = JsonSchemaType.Boolean }
    };
}
