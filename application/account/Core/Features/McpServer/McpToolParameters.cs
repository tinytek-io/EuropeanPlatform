using ModelContextProtocol.Server;

namespace Account.Features.McpServer;

/// <summary>
///     Every parameter of a tool that is not a service is published as an argument the calling AI fills in. Who the
///     user is and which tenant they act in must come from the token, never from such an argument, so a tool that
///     asks for either is refused when the application starts.
/// </summary>
public static class McpToolParameters
{
    private static readonly string[] IdentityParameters = ["tenantid", "userid"];

    public static void RefuseIdentityParameters(IEnumerable<McpServerTool> tools)
    {
        foreach (var tool in tools)
        {
            if (!tool.ProtocolTool.InputSchema.TryGetProperty("properties", out var parameters)) continue;

            var identityParameter = parameters.EnumerateObject().Select(parameter => parameter.Name).FirstOrDefault(IsIdentityParameter);
            if (identityParameter is not null)
            {
                throw new InvalidOperationException(
                    $"The MCP tool '{tool.ProtocolTool.Name}' takes '{identityParameter}' as an argument. Read the user and tenant from the execution context instead."
                );
            }
        }
    }

    private static bool IsIdentityParameter(string name)
    {
        return IdentityParameters.Contains(name.Replace("_", "").Replace("-", "").ToLowerInvariant());
    }
}
