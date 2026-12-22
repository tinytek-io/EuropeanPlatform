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
        var node = JsonNode.Parse(schema.GetRawText())!;
        SplitTypeLists(node);
        return JsonSerializer.SerializeToElement(node);
    }

    private static void SplitTypeLists(JsonNode? node)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array) SplitTypeLists(item);
            return;
        }

        if (node is not JsonObject schema) return;

        foreach (var (_, value) in schema.ToArray()) SplitTypeLists(value);

        // The other keywords stay where they are: each applies only to values of its own type, so the meaning is kept.
        // A schema that already has branches is left alone, since adding to them would change what it accepts.
        if (schema["type"] is not JsonArray types || schema.ContainsKey("anyOf")) return;

        schema.Remove("type");
        schema["anyOf"] = new JsonArray(types.Select(type => (JsonNode)new JsonObject { ["type"] = type!.GetValue<string>() }).ToArray());
    }
}
