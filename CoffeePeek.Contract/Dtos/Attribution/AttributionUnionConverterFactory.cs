using System.Text.Json;
using System.Text.Json.Serialization;
namespace CoffeePeek.Contract.Dtos.Attribution;
/// <summary>Rejects fields from another discriminator branch, including explicit null fields.</summary>
public sealed class AttributionUnionConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type type) => type == typeof(AttributionDestinationDto) || type == typeof(AttributionEntryDto);
    public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) => type == typeof(AttributionDestinationDto) ? new UnionConverter<AttributionDestinationDto>() : new UnionConverter<AttributionEntryDto>();
    private sealed class UnionConverter<T> : JsonConverter<T>
    {
        private static JsonSerializerOptions Inner(JsonSerializerOptions options)
        {
            var copy = new JsonSerializerOptions(options);
            for (var i = copy.Converters.Count - 1; i >= 0; i--)
                if (copy.Converters[i] is AttributionUnionConverterFactory)
                    copy.Converters.RemoveAt(i);
            return copy;
        }
        public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var element = doc.RootElement;
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("kind", out var discriminator) || discriminator.ValueKind != JsonValueKind.String)
                throw new JsonException("Invalid attribution discriminator.");
            var kind = discriminator.GetString();
            string[] allowed = typeof(T) == typeof(AttributionDestinationDto) ? kind switch
            {
                "home" => ["kind"],
                "catalog" => ["kind", "catalog"],
                "entity" => ["kind", "entityType", "slug"],
                "check_in" => ["kind", "id"],
                "collection" => ["kind", "publicSlug"],
                _ => []
            }
                : kind switch
                {
                    "tracked_link" or "explicit_code" => ["kind", "code"],
                    "external" => ["kind", "landingPath", "utm", "referrerOrigin"],
                    "handoff" => ["kind", "handoffToken", "transport"],
                    _ => []
                };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!allowed.Contains(property.Name) || property.Value.ValueKind == JsonValueKind.Null || !seen.Add(property.Name))
                    throw new JsonException("Invalid attribution union field.");
            return element.Deserialize<T>(Inner(options));
        }
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            var inner = Inner(options);
            inner.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            JsonSerializer.Serialize(writer, value, inner);
        }
    }
}
