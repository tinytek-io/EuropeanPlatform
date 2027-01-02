using Account.Features.Subscriptions.Domain;

namespace Account.Features.Subscriptions.Shared;

public static class SubscriptionPlanExtensions
{
    extension(SubscriptionPlan target)
    {
        /// <summary>Relies on enum ordering: higher values = higher-tier plans</summary>
        public bool IsUpgradeFrom(SubscriptionPlan current)
        {
            return target > current;
        }

        public bool IsDowngradeFrom(SubscriptionPlan current)
        {
            return target < current;
        }
    }
}
