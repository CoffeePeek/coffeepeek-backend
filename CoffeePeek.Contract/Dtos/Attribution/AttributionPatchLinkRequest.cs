using System.Text.Json;
using System.Text.Json.Serialization;
namespace CoffeePeek.Contract.Dtos.Attribution;
/// <summary>Absent fields are unchanged. Only publisher profileUrl accepts explicit null.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionPatchLinkRequest
{
    public JsonElement Title
    {
        get; init;
    }
    public JsonElement State
    {
        get; init;
    }
    public JsonElement TrackingEnabled
    {
        get; init;
    }
}
