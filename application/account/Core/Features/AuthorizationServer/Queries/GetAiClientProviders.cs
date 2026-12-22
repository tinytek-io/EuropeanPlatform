using Account.Features.AuthorizationServer.Domain;
using Account.Features.Tenants.Domain;
using JetBrains.Annotations;
using SharedKernel.Cqrs;

namespace Account.Features.AuthorizationServer.Queries;

[PublicAPI]
public sealed record GetAiClientProvidersQuery : IRequest<Result<AiClientProvidersResponse>>;

[PublicAPI]
public sealed record AiClientProvidersResponse(AiClientProviderResponse[] Providers);

[PublicAPI]
public sealed record AiClientProviderResponse(string Key, string Name, AiClientProviderGroup Group, bool IsAllowed);

/// <summary>The AI client providers an owner can choose from, and which of them the account allows.</summary>
public sealed class GetAiClientProvidersHandler(AiClientProviderCatalog providerCatalog, ITenantRepository tenantRepository)
    : IRequestHandler<GetAiClientProvidersQuery, Result<AiClientProvidersResponse>>
{
    public async Task<Result<AiClientProvidersResponse>> Handle(GetAiClientProvidersQuery query, CancellationToken cancellationToken)
    {
        var tenant = await tenantRepository.GetCurrentTenantAsync(cancellationToken);
        if (tenant is null) return Result<AiClientProvidersResponse>.NotFound("The account no longer exists.");

        var providers = providerCatalog.Offered
            .Select(provider => new AiClientProviderResponse(provider.Key, provider.Name, provider.Group, tenant.Allows(provider)))
            .ToArray();
        return new AiClientProvidersResponse(providers);
    }
}
