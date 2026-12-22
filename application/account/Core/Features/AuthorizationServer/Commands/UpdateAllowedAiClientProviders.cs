using Account.Features.AuthorizationServer.Domain;
using Account.Features.Tenants.Domain;
using Account.Features.Users.Domain;
using FluentValidation;
using JetBrains.Annotations;
using SharedKernel.Cqrs;
using SharedKernel.ExecutionContext;
using SharedKernel.Telemetry;

namespace Account.Features.AuthorizationServer.Commands;

/// <summary>
///     The owner's choice of AI client providers whose clients may connect. It takes effect on each client's next
///     authorization or token refresh, so a removed provider is cut off within the access token lifetime.
/// </summary>
[PublicAPI]
public sealed record UpdateAllowedAiClientProvidersCommand(string[] AllowedProviders) : ICommand, IRequest<Result>;

public sealed class UpdateAllowedAiClientProvidersValidator : AbstractValidator<UpdateAllowedAiClientProvidersCommand>
{
    public UpdateAllowedAiClientProvidersValidator(AiClientProviderCatalog providerCatalog)
    {
        RuleFor(x => x.AllowedProviders)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithMessage("Allowed providers must be distinct, known AI client providers.")
            .Must(keys => keys.All(key => providerCatalog.Offered.Any(provider => provider.Key == key)) && keys.Distinct().Count() == keys.Length)
            .WithMessage("Allowed providers must be distinct, known AI client providers.");
    }
}

public sealed class UpdateAllowedAiClientProvidersHandler(ITenantRepository tenantRepository, IExecutionContext executionContext, ITelemetryEventsCollector events)
    : IRequestHandler<UpdateAllowedAiClientProvidersCommand, Result>
{
    public async Task<Result> Handle(UpdateAllowedAiClientProvidersCommand command, CancellationToken cancellationToken)
    {
        if (executionContext.UserInfo.Role != nameof(UserRole.Owner))
        {
            return Result.Forbidden("Only owners can choose which AI clients may connect.");
        }

        var tenant = await tenantRepository.GetCurrentTenantAsync(cancellationToken);
        if (tenant is null) return Result.NotFound("The account no longer exists.");

        tenant.AllowAiClientProviders([.. command.AllowedProviders]);
        tenantRepository.Update(tenant);

        events.CollectEvent(new AllowedAiClientProvidersUpdated(string.Join(',', command.AllowedProviders)));

        return Result.Success();
    }
}
