using System.Text.Json;
using System.Text.Json.Nodes;

namespace TransactionProcessing.ConfigurationService.Hosting;

/// <summary>Merges JSON configuration layers in their supplied order.</summary>
public static class ConfigurationJsonMerger
{
    /// <summary>Merges object documents recursively. Later scalar, array, null, or object values win.</summary>
    public static string Merge(IEnumerable<string> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        JsonObject merged = new();
        foreach (string document in documents)
        {
            using JsonDocument parsed = JsonDocument.Parse(document);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("A configuration layer must be a JSON object.");
            }

            JsonObject incoming = JsonNode.Parse(parsed.RootElement.GetRawText())!.AsObject();
            MergeInto(merged, incoming);
        }

        return merged.ToJsonString(new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static void MergeInto(JsonObject target, JsonObject incoming)
    {
        foreach ((string key, JsonNode? nextValue) in incoming)
        {
            string? matchingKey = target.Select(property => property.Key)
                .FirstOrDefault(existingKey => string.Equals(existingKey, key, StringComparison.OrdinalIgnoreCase));
            string targetKey = matchingKey ?? key;

            if (matchingKey is not null && target[targetKey] is JsonObject currentObject && nextValue is JsonObject nextObject)
            {
                MergeInto(currentObject, nextObject);
            }
            else
            {
                target[targetKey] = nextValue?.DeepClone();
            }
        }
    }
}
