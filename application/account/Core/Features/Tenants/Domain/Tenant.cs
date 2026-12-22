using System.Collections.Immutable;
using Account.Features.AuthorizationServer.Domain;
using Account.Features.Subscriptions.Domain;
using SharedKernel.Domain;
using SharedKernel.FeatureFlags;

namespace Account.Features.Tenants.Domain;

public sealed class Tenant : SoftDeletableAggregateRoot<TenantId>
{
    private Tenant(int rolloutBucket) : base(TenantId.NewId())
    {
        State = TenantState.Active;
        Plan = SubscriptionPlan.Basis;
        Logo = new Logo();
        RolloutBucket = rolloutBucket;
        AllowedAiClientProviders = [];
    }

    public string Name { get; private set; } = string.Empty;

    public TenantState State { get; private set; }

    public SubscriptionPlan Plan { get; private set; }

    public SuspensionReason? SuspensionReason { get; private set; }

    public DateTimeOffset? SuspendedAt { get; private set; }

    public Logo Logo { get; private set; }

    public int RolloutBucket { get; private set; }

    public AbInclusionPin? AbInclusionPin { get; private set; }

    /// <summary>
    ///     The keys of the AI client providers whose clients may connect to this tenant. None until an owner chooses, so
    ///     the set of clients that can reach a tenant never grows without its owner's say.
    /// </summary>
    public ImmutableArray<string> AllowedAiClientProviders { get; private set; }

    public static Tenant Create(string email, int existingCount)
    {
        var tenant = new Tenant(RolloutBucketHasher.ComputeRolloutBucket(existingCount));
        tenant.AddDomainEvent(new TenantCreatedEvent(tenant.Id, email));
        return tenant;
    }

    public void Suspend(SuspensionReason reason, DateTimeOffset suspendedAt)
    {
        State = TenantState.Suspended;
        SuspensionReason = reason;
        SuspendedAt = suspendedAt;
    }

    public void Activate()
    {
        State = TenantState.Active;
        SuspensionReason = null;
        SuspendedAt = null;
    }

    public void Update(string tenantName)
    {
        Name = tenantName;
    }

    public void UpdateLogo(string logoUrl)
    {
        Logo = new Logo(logoUrl, Logo.Version + 1);
    }

    public void RemoveLogo()
    {
        Logo = new Logo(Version: Logo.Version);
    }

    public void UpdatePlan(SubscriptionPlan plan)
    {
        Plan = plan;
    }

    public void SetAbInclusionPin(AbInclusionPin? abInclusionPin)
    {
        AbInclusionPin = abInclusionPin;
    }

    public void AllowAiClientProviders(ImmutableArray<string> providerKeys)
    {
        AllowedAiClientProviders = providerKeys;
    }

    public bool Allows(AiClientProvider provider)
    {
        return AllowedAiClientProviders.Contains(provider.Key);
    }
}

public sealed record Logo(string? Url = null, int Version = 0);
