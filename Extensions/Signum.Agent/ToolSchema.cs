using Microsoft.Extensions.AI;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Signum.Agent;

/// <summary>
/// The JSON Schema of the tools' parameters, in the subset every MCP host and model provider understands: a single <c>type</c> per
/// schema, and no schema that says nothing (<c>true</c> or <c>{}</c>), which .NET generates for nullables, <see cref="object"/> and
/// types with a custom converter like <see cref="Lite{T}"/>. The tools read the same JSON as before.
/// </summary>
static class ToolSchema
{
    public static readonly AIJsonSchemaCreateOptions Options = new AIJsonSchemaCreateOptions { TransformSchemaNode = Transform };

    static JsonNode Transform(AIJsonSchemaCreateContext context, JsonNode node)
    {
        var type = context.TypeInfo.Type;

        if (IsUntyped(node))
            return Describe(type, node);

        // The exporter does not call back for the elements of a list whose type has a custom converter
        if (node is JsonObject list && list["items"] is { } items && IsUntyped(items) && type.ElementType() is { } elementType)
            list["items"] = Describe(elementType, items.DeepClone());

        if (node is JsonObject obj && obj["type"] is JsonArray types)
        {
            var notNull = types.Select(t => t!.GetValue<string>()).Where(t => t != "null").ToList();
            if (notNull.Count != 1)
                return node;

            var nullable = types.Count > 1;
            obj["type"] = notNull.Single();
            if (nullable && obj["enum"] is JsonArray values)
                obj["enum"] = new JsonArray(values.Where(v => v != null).Select(v => v!.DeepClone()).ToArray());

            // A property that is not required: leaving it out already means null
            if (!nullable || context.PropertyInfo != null)
                return obj;

            // A parameter or an element of a list, where null is a value of its own
            var result = new JsonObject();
            if (obj["description"] is { } description)
            {
                obj.Remove("description");
                result["description"] = description;
            }
            result["anyOf"] = new JsonArray(obj, new JsonObject { ["type"] = "null" });
            return result;
        }

        return node;
    }

    static JsonNode Describe(Type type, JsonNode untyped)
    {
        var result =
            type.IsLite() ? LiteSchema() :
            type == typeof(object) || type == typeof(JsonElement) || type == typeof(JsonNode) ? AnyValueSchema() :
            null;

        if (result == null)
            return untyped;

        if (untyped is JsonObject old && old["description"] is { } description)
            result["description"] = description.DeepClone();

        return result;
    }

    static bool IsUntyped(JsonNode node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) && b ||
        node is JsonObject obj && obj.All(kvp => kvp.Key is "description" or "title" or "default");

    static JsonObject Typed(string type) => new JsonObject { ["type"] = type };

    /// <summary>What <c>LiteJsonConverter</c> reads: the id may be a number, or a string (Guid ids).</summary>
    static JsonObject LiteSchema() => new JsonObject
    {
        ["type"] = "object",
        ["description"] = "A reference to an entity (Lite), as returned by AutoCompleteLite",
        ["properties"] = new JsonObject
        {
            ["EntityType"] = new JsonObject { ["type"] = "string", ["description"] = "The clean name of the entity type" },
            ["id"] = new JsonObject { ["anyOf"] = new JsonArray(Typed("integer"), Typed("string")) },
            ["model"] = new JsonObject { ["type"] = "string", ["description"] = "The text of the entity, only informative" },
        },
        ["required"] = new JsonArray("EntityType", "id"),
    };

    static JsonObject AnyValueSchema() => new JsonObject
    {
        ["anyOf"] = new JsonArray(
            Typed("string"),
            Typed("number"),
            Typed("boolean"),
            Typed("object"),
            new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["anyOf"] = new JsonArray(Typed("string"), Typed("number"), Typed("boolean"), Typed("object"), Typed("null")) },
            }),
    };
}
