using Account.Features.Tenants.Domain;
using Account.Features.Users.Domain;
using JetBrains.Annotations;
using ModelContextProtocol.Server;

namespace Account.Features.McpServer.Tools;

[PublicAPI]
public sealed record WhoAmIResponse(string? FirstName, string? LastName, string Role, string TenantName);

/// <summary>
///     Tells a connected AI client who it acts for and in which tenant. It exists so the whole connection (sign-in,
///     consent, token, tenant scoping) can be tried from a real client.
/// </summary>
[McpServerToolType]
public sealed class WhoAmITool(IUserRepository userRepository, ITenantRepository tenantRepository)
{
    [McpServerTool(Name = "who_am_i", Title = "Who am I", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the name and role of the signed-in user and the name of the account the user acts in.")]
    public async Task<WhoAmIResponse> WhoAmI(CancellationToken cancellationToken)
    {
        var user = await userRepository.GetLoggedInUserAsync(cancellationToken);
        var tenant = await tenantRepository.GetCurrentTenantAsync(cancellationToken);
        return new WhoAmIResponse(user.FirstName, user.LastName, user.Role.ToString(), tenant!.Name);
    }
}
