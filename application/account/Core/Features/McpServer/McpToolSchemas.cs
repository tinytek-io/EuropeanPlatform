using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;

namespace Account.Features.McpServer;

/// <summary>
///     The schema of a nullable value is generated with a list of types (<c>"type": ["string", "null"]</c>). That is
///     legal JSON Schema, but AI clients that read <c>type</c> as one name reject the tool or drop the constraint. The
///     list is published as <c>anyOf</c> branches with one type each, which accepts exactly the same values.
/// </summary>
public static class McpToolSchemas
{
    /// <summary>Keywords whose value is one schema or a list of schemas.</summary>
    private static readonly string[] SchemaKeywords =
    [
        "items", "prefixItems", "additionalItems", "contains", "additionalProperties", "unevaluatedItems", "unevaluatedProperties",
        "propertyNames", "contentSchema", "not", "if", "then", "else", "anyOf", "allOf", "oneOf"
    ];

    /// <summary>Keywords whose value maps names to schemas.</summary>
    private static readonly string[] SchemaMapKeywords = ["properties", "patternProperties", "dependentSchemas", "$defs", "definitions"];

    public static void PublishOneTypePerSchema(IEnumerable<McpServerTool> tools)
    {
        foreach (var tool in tools)
        {
            tool.ProtocolTool.InputSchema = WithOneTypePerSchema(tool.ProtocolTool.InputSchema);
            if (tool.ProtocolTool.OutputSchema is { } outputSchema) tool.ProtocolTool.OutputSchema = WithOneTypePerSchema(outputSchema);
        }
    }

    public static JsonElement WithOneTypePerSchema(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText());
        SplitTypeLists(node);
        return JsonSerializer.SerializeToElement(node);
    }

    private static void SplitTypeLists(JsonNode? node)
    {
        if (node is not JsonObject schema) return;

        // Only the keywords that hold schemas are followed. The value of const, enum, default or examples is data,
        // so an object there that happens to have a "type" member is not a schema and must stay as it is.
        foreach (var keyword in SchemaKeywords)
        {
            if (schema[keyword] is JsonArray schemas)
            {
                foreach (var item in schemas)
                {
                    SplitTypeLists(item);
                }
            }
            else
            {
                SplitTypeLists(schema[keyword]);
            }
        }

        foreach (var keyword in SchemaMapKeywords)
        {
            if (schema[keyword] is not JsonObject schemasByName) continue;
            foreach (var (_, member) in schemasByName)
            {
                SplitTypeLists(member);
            }
        }

        // The other keywords stay where they are: each applies only to values of its own type, so the meaning is kept.
        // A schema that already has branches is left alone, since adding to them would change what it accepts.
        if (schema["type"] is not JsonArray types || schema.ContainsKey("anyOf")) return;

        schema.Remove("type");
        schema["anyOf"] = new JsonArray(types.Select(type => (JsonNode)new JsonObject { ["type"] = type!.GetValue<string>() }).ToArray());
    }
}
